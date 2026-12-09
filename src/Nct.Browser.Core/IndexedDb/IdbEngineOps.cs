// IdbEngine operation execution: reads, writes, cursors and the
// upgrade schema operations. All runs on engine tasks, inside one
// SQLite IMMEDIATE transaction per readwrite/versionchange IDB
// transaction (begun lazily at the first write).
//
// Key rules applied here (the bindings convert script values to
// canonical key JSON first, throwing DataError at the boundary):
// out-of-line stores need an explicit key or autoIncrement; inline
// stores extract from the value (generated when missing under
// autoIncrement, injected back into the clone); an explicit key
// with an inline path is a DataError; add() over an existing key
// and unique-index collisions are ConstraintError. The key
// generator advances past explicit numeric keys and aborts roll
// the SQLite transaction back, generator included.
using System.Text.Json;

namespace Nct.Browser.Core.IndexedDb;

public sealed partial class IdbEngine
{
    private const int CursorPage = 64;

    private IdbRequestResult Perform(IdbRequestHandle request)
    {
        var transaction = request.Transaction;
        var store = Manager.GetStore(transaction.Connection.Record.Origin);
        return request.Operation switch
        {
            IdbGetOp op => PerformGet(store, op),
            IdbGetAllOp op => PerformGetAll(store, op),
            IdbCountOp op => PerformCount(store, op),
            IdbPutOp op => PerformPut(store, transaction, op),
            IdbDeleteOp op => PerformDelete(store, transaction, op),
            IdbDeleteRangeOp op => PerformDeleteRange(store, op),
            IdbClearOp op => PerformClear(store, op),
            IdbOpenCursorOp op => PerformOpenCursor(store, transaction, op),
            IdbCursorStepOp op => PerformCursorStep(store, transaction, op),
            IdbCursorWriteOp op => PerformCursorWrite(store, transaction, op),
            IdbCreateStoreOp or IdbDeleteStoreOp or IdbRenameStoreOp or IdbCreateIndexOp or IdbDeleteIndexOp or IdbRenameIndexOp
                => throw new IdbRequestException("InvalidStateError", "Schema changes run synchronously in the upgrade transaction."),
            _ => throw new IdbRequestException("UnknownError", "Unknown operation."),
        };
    }

    private IdbRequestResult PerformCount(IIdbStore store, IdbCountOp op)
    {
        var (lower, lowerOpen, upper, upperOpen) = RangeBounds(op.Range);
        long count = op.IndexId is { } indexId
            ? store.CountIndexRange(indexId, lower, lowerOpen, upper, upperOpen)
            : store.CountRange(op.StoreId, lower, lowerOpen, upper, upperOpen);
        return new IdbRequestResult(null, null, null, count, null, false);
    }

    private IdbRequestResult PerformGet(IIdbStore store, IdbGetOp op)
    {
        if (op.IndexId is { } indexId)
        {
            var blob = IdbKey.ToSortBlob(op.Key);
            var rows = store.IterateIndexRange(indexId, op.StoreId, blob, false, blob, false, descending: false, limit: 1);
            if (rows.Count == 0) return new IdbRequestResult(null, null, null, null, null, false);
            var row = rows[0];
            return new IdbRequestResult(row.ValueJson, row.PrimaryKeyJson, row.PrimaryKeyJson, null, null, false);
        }
        var record = store.GetRecord(op.StoreId, IdbKey.ToSortBlob(op.Key));
        if (record is null) return new IdbRequestResult(null, null, null, null, null, false);
        return new IdbRequestResult(record.Value.ValueJson, record.Value.KeyJson, record.Value.KeyJson, null, null, false);
    }

    private IdbRequestResult PerformGetAll(IIdbStore store, IdbGetAllOp op)
    {
        var (lower, lowerOpen, upper, upperOpen) = RangeBounds(op.Range);
        if (op.IndexId is { } indexId)
        {
            var rows = store.IterateIndexRange(indexId, op.StoreId, lower, lowerOpen, upper, upperOpen, op.Descending, op.Limit);
            if (op.KeysOnly)
                return JsonArray(rows.Select(r => (r.PrimaryKeyJson, (string?)null, (string?)null)));
            if (op.Records)
                return JsonArray(rows.Select(r => (r.ValueJson, r.IndexKeyJson, r.PrimaryKeyJson)));
            return JsonArray(rows.Select(r => (r.ValueJson, (string?)null, (string?)null)));
        }
        var recs = store.IterateRange(op.StoreId, lower, lowerOpen, upper, upperOpen, op.Descending, op.Limit);
        if (op.KeysOnly)
            return JsonArray(recs.Select(r => (r.KeyJson, (string?)null, (string?)null)));
        if (op.Records)
            return JsonArray(recs.Select(r => (r.ValueJson, r.KeyJson, r.KeyJson)));
        return JsonArray(recs.Select(r => (r.ValueJson, (string?)null, (string?)null)));
    }

    private static IdbRequestResult JsonArray(IEnumerable<(string? Value, string? Key, string? Primary)> rows)
    {
        using var stream = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var (value, key, primary) in rows)
            {
                if (key is null && primary is null)
                {
                    writer.WriteRawValue(value ?? "null");
                    continue;
                }
                writer.WriteStartObject();
                writer.WritePropertyName("key");
                writer.WriteRawValue(key ?? "null");
                writer.WritePropertyName("primaryKey");
                writer.WriteRawValue(primary ?? "null");
                writer.WritePropertyName("value");
                writer.WriteRawValue(value ?? "null");
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        return new IdbRequestResult(System.Text.Encoding.UTF8.GetString(stream.ToArray()), null, null, null, null, false);
    }

    private static (byte[]? Lower, bool LowerOpen, byte[]? Upper, bool UpperOpen) RangeBounds(IdbRange? range)
    {
        if (range is null) return (null, false, null, false);
        return (range.LowerBlob, range.LowerOpen, range.UpperBlob, range.UpperOpen);
    }

    private IdbRequestResult PerformPut(IIdbStore store, IdbTransaction transaction, IdbPutOp op)
    {
        var info = StoreInfo(store, transaction, op.StoreId);
        var (key, valueJson) = ResolvePutKey(store, info, op.ValueJson, op.Key);
        var keyBlob = IdbKey.ToSortBlob(key);
        var keyJson = key.ToCanonicalJson();
        CheckUnique(store, info, keyBlob, valueJson, ignorePrimary: op.Overwrite ? keyBlob : null);
        if (!op.Overwrite && store.GetRecord(op.StoreId, keyBlob) is not null)
            throw new IdbRequestException("ConstraintError", "A record with this key already exists.");
        store.PutRecord(op.StoreId, keyBlob, keyJson, valueJson);
        MaintainIndexes(store, info, keyBlob, keyJson, valueJson);
        return new IdbRequestResult(null, keyJson, keyJson, null, null, false);
    }

    private (IdbKey Key, string ValueJson) ResolvePutKey(IIdbStore store, IdbStoreInfo info, string valueJson, IdbKey? explicitKey)
    {
        if (info.KeyPathJson is null)
        {
            if (explicitKey is not null) return (explicitKey, valueJson);
            if (info.AutoIncrement)
            {
                long generated = store.AllocateKey(info.DbName, info.Name);
                return (IdbKey.FromNumber(generated), valueJson);
            }
            throw new IdbRequestException("DataError", "A key is required for an out-of-line store without a key generator.");
        }
        if (explicitKey is not null)
            throw new IdbRequestException("DataError", "The store uses in-line keys but a key was also provided.");
        if (ExtractKey is null) throw new IdbRequestException("UnknownError", "The key extractor is not installed.");
        string? extractedJson;
        try { extractedJson = ExtractKey(valueJson, info.KeyPathJson); }
        catch (IdbJsException ex) { throw new IdbRequestException(ex.Name, ex.Message); }
        if (extractedJson is not null)
        {
            var extracted = ParseKey(extractedJson);
            MaybeBumpGenerator(store, info, extracted);
            return (extracted, valueJson);
        }
        if (info.AutoIncrement)
        {
            long generated = store.AllocateKey(info.DbName, info.Name);
            if (InjectKey is null) throw new IdbRequestException("UnknownError", "The key injector is not installed.");
            string updated;
            try { updated = InjectKey(valueJson, info.KeyPathJson, IdbKey.FromNumber(generated).ToCanonicalJson()); }
            catch (IdbJsException ex) { throw new IdbRequestException(ex.Name, ex.Message); }
            return (IdbKey.FromNumber(generated), updated);
        }
        throw new IdbRequestException("DataError", "The value yields no key for the store's key path.");
    }

    private static void MaybeBumpGenerator(IIdbStore store, IdbStoreInfo info, IdbKey key)
    {
        if (!info.AutoIncrement || key.Type != IdbKeyType.Number) return;
        if (key.NumberValue > info.LastKey && double.IsFinite(key.NumberValue) && key.NumberValue == Math.Floor(key.NumberValue) && key.NumberValue >= 1)
        {
            while (store.AllocateKey(info.DbName, info.Name) < (long)key.NumberValue) { }
        }
    }

    private void CheckUnique(IIdbStore store, IdbStoreInfo info, byte[] primaryBlob, string valueJson, byte[]? ignorePrimary)
    {
        foreach (var index in store.ListIndexes(info.Id))
        {
            if (!index.Unique) continue;
            var keys = IndexKeysFor(info, index, valueJson);
            foreach (var indexKey in keys)
            {
                var blob = IdbKey.ToSortBlob(indexKey);
                var rows = store.IterateIndexRange(index.Id, info.Id, blob, false, blob, false, descending: false, limit: 1);
                if (rows.Count > 0 && (ignorePrimary is null || !rows[0].PrimaryKeyBlob.AsSpan().SequenceEqual(ignorePrimary)))
                    throw new IdbRequestException("ConstraintError", $"The unique index '{index.Name}' already holds this value.");
            }
        }
    }

    private void MaintainIndexes(IIdbStore store, IdbStoreInfo info, byte[] primaryBlob, string primaryJson, string valueJson)
    {
        foreach (var index in store.ListIndexes(info.Id))
        {
            var entries = IndexKeysFor(info, index, valueJson)
                .Select(k => (IdbKey.ToSortBlob(k), k.ToCanonicalJson()))
                .ToList();
            store.ReplaceIndexEntries(index.Id, primaryBlob, primaryJson, entries);
        }
    }

    private IReadOnlyList<IdbKey> IndexKeysFor(IdbStoreInfo info, IdbIndexInfo index, string valueJson)
    {
        if (ExtractIndexKeys is null) throw new IdbRequestException("UnknownError", "The key extractor is not installed.");
        IReadOnlyList<string> jsons;
        try { jsons = ExtractIndexKeys(valueJson, index.KeyPathJson, index.MultiEntry); }
        catch (IdbJsException ex) { throw new IdbRequestException(ex.Name, ex.Message); }
        var keys = new List<IdbKey>();
        foreach (var json in jsons) keys.Add(ParseKey(json));
        return keys;
    }

    private static IdbKey ParseKey(string canonicalJson)
    {
        try { return IdbKey.ParseCanonicalJson(canonicalJson); }
        catch (IdbKeyException ex) { throw new IdbRequestException("DataError", ex.Message); }
    }

    private IdbRequestResult PerformDelete(IIdbStore store, IdbTransaction transaction, IdbDeleteOp op)
    {
        _ = StoreInfo(store, transaction, op.StoreId);
        var blob = IdbKey.ToSortBlob(op.Key);
        if (store.DeleteRecord(op.StoreId, blob))
            foreach (var index in store.ListIndexes(op.StoreId))
                store.DeleteIndexEntriesForPrimary(index.Id, blob);
        return new IdbRequestResult(null, null, null, null, null, false);
    }

    private IdbRequestResult PerformDeleteRange(IIdbStore store, IdbDeleteRangeOp op)
    {
        var (lower, lowerOpen, upper, upperOpen) = RangeBounds(op.Range);
        var rows = store.IterateRange(op.StoreId, lower, lowerOpen, upper, upperOpen, descending: false, long.MaxValue);
        var indexes = store.ListIndexes(op.StoreId);
        foreach (var row in rows)
        {
            store.DeleteRecord(op.StoreId, row.KeyBlob);
            foreach (var index in indexes) store.DeleteIndexEntriesForPrimary(index.Id, row.KeyBlob);
        }
        return new IdbRequestResult(null, null, null, rows.Count, null, false);
    }

    private IdbRequestResult PerformClear(IIdbStore store, IdbClearOp op)
    {
        store.ClearStore(op.StoreId);
        store.DeleteIndexEntriesForStore(op.StoreId);
        return new IdbRequestResult(null, null, null, null, null, false);
    }

    private IdbRequestResult PerformOpenCursor(IIdbStore store, IdbTransaction transaction, IdbOpenCursorOp op)
    {
        var cursor = new IdbCursorState
        {
            StoreId = op.StoreId,
            IndexId = op.IndexId,
            Range = op.Range,
            Direction = op.Direction,
            KeyOnly = op.KeyOnly,
        };
        transaction.Cursors[cursor.Id] = cursor;
        PositionCursor(store, cursor, initial: true);
        if (cursor.Exhausted)
            return new IdbRequestResult(null, null, null, null, cursor.Id, true);
        return CursorResult(cursor);
    }

    private IdbRequestResult PerformCursorStep(IIdbStore store, IdbTransaction transaction, IdbCursorStepOp op)
    {
        var cursor = transaction.Cursors[op.CursorId];
        if (op.Key is not null || op.PrimaryKey is not null)
            ApplyCursorJump(cursor, op.Key, op.PrimaryKey);
        long steps = op.Count ?? 1;
        for (long i = 0; i < steps; i++)
        {
            if (cursor.Exhausted) break;
            AdvancePosition(cursor);
            PositionCursor(store, cursor, initial: false);
        }
        if (cursor.Exhausted)
            return new IdbRequestResult(null, null, null, null, cursor.Id, true);
        return CursorResult(cursor);
    }

    private static void ApplyCursorJump(IdbCursorState cursor, IdbKey? key, IdbKey? primaryKey)
    {
        if (cursor.IndexId is null && primaryKey is not null)
            throw new IdbRequestException("InvalidAccessError", "continuePrimaryKey requires an index cursor.");
        var keyBlob = key is null ? null : IdbKey.ToSortBlob(key);
        var keyJson = key?.ToCanonicalJson();
        var primaryBlob = primaryKey is null ? null : IdbKey.ToSortBlob(primaryKey);
        if (!cursor.Descending)
        {
            cursor.Range = new IdbRange
            {
                LowerBlob = keyBlob,
                LowerJson = keyJson,
                LowerOpen = keyBlob is null,
                UpperBlob = cursor.Range?.UpperBlob,
                UpperJson = cursor.Range?.UpperJson,
                UpperOpen = cursor.Range?.UpperOpen ?? false,
            };
        }
        else
        {
            cursor.Range = new IdbRange
            {
                UpperBlob = keyBlob,
                UpperJson = keyJson,
                UpperOpen = keyBlob is null,
                LowerBlob = cursor.Range?.LowerBlob,
                LowerJson = cursor.Range?.LowerJson,
                LowerOpen = cursor.Range?.LowerOpen ?? false,
            };
        }
        if (primaryKey is not null)
        {
            cursor.LastIndexBlob = keyBlob;
            cursor.LastPrimaryBlob = primaryBlob;
        }
        else if (keyBlob is not null)
        {
            cursor.LastIndexBlob = null;
            cursor.LastPrimaryBlob = null;
        }
    }

    private static void AdvancePosition(IdbCursorState cursor)
    {
        cursor.LastIndexBlob = cursor.CurrentIndexBlob;
        cursor.LastPrimaryBlob = cursor.CurrentPrimaryBlob;
        cursor.CurrentIndexBlob = null;
        cursor.CurrentPrimaryBlob = null;
    }

    private void PositionCursor(IIdbStore store, IdbCursorState cursor, bool initial)
    {
        var (lower, lowerOpen, upper, upperOpen) = RangeBounds(cursor.Range);
        for (; ; )
        {
            var rows = cursor.IndexId is { } indexId
                ? store.IterateIndexRange(indexId, cursor.StoreId, lower, lowerOpen, upper, upperOpen, cursor.Descending, CursorPage)
                    .Select(r => (IndexBlob: r.IndexKeyBlob, IndexJson: r.IndexKeyJson, PrimaryBlob: r.PrimaryKeyBlob, PrimaryJson: r.PrimaryKeyJson, Value: cursor.KeyOnly ? null : r.ValueJson))
                    .ToList()
                : store.IterateRange(cursor.StoreId, lower, lowerOpen, upper, upperOpen, cursor.Descending, CursorPage)
                    .Select(r => (IndexBlob: r.KeyBlob, IndexJson: r.KeyJson, PrimaryBlob: r.KeyBlob, PrimaryJson: r.KeyJson, Value: cursor.KeyOnly ? null : r.ValueJson))
                    .ToList();
            bool any = false;
            foreach (var row in rows)
            {
                any = true;
                if (!PassesPosition(cursor, row.IndexBlob, row.PrimaryBlob, initial)) continue;
                cursor.CurrentIndexBlob = row.IndexBlob;
                cursor.CurrentPrimaryBlob = row.PrimaryBlob;
                cursor.CurrentIndexJson = row.IndexJson;
                cursor.CurrentPrimaryJson = row.PrimaryJson;
                cursor.CurrentValueJson = row.Value;
                cursor.Exhausted = false;
                if (!initial) cursor.Range = cursor.Descending
                    ? new IdbRange { LowerBlob = lower, LowerJson = cursor.Range?.LowerJson, LowerOpen = lowerOpen, UpperBlob = row.IndexBlob, UpperJson = row.IndexJson, UpperOpen = true }
                    : new IdbRange { LowerBlob = row.IndexBlob, LowerJson = row.IndexJson, LowerOpen = true, UpperBlob = upper, UpperJson = cursor.Range?.UpperJson, UpperOpen = upperOpen };
                return;
            }
            if (!any || rows.Count < CursorPage)
            {
                cursor.Exhausted = true;
                return;
            }
            var last = rows[^1];
            if (!cursor.Descending) { lower = last.IndexBlob; lowerOpen = true; }
            else { upper = last.IndexBlob; upperOpen = true; }
        }
    }

    private static bool PassesPosition(IdbCursorState cursor, byte[] indexBlob, byte[] primaryBlob, bool initial)
    {
        if (cursor.Unique)
        {
            if (cursor.LastIndexBlob is not null && indexBlob.AsSpan().SequenceEqual(cursor.LastIndexBlob)) return false;
            return true;
        }
        if (cursor.LastIndexBlob is null) return true;
        int order = indexBlob.AsSpan().SequenceCompareTo(cursor.LastIndexBlob);
        if (!cursor.Descending)
        {
            if (order < 0) return false;
            if (order > 0) return true;
            if (cursor.LastPrimaryBlob is null) return !initial;
            return primaryBlob.AsSpan().SequenceCompareTo(cursor.LastPrimaryBlob) > 0;
        }
        if (order > 0) return false;
        if (order < 0) return true;
        if (cursor.LastPrimaryBlob is null) return !initial;
        return primaryBlob.AsSpan().SequenceCompareTo(cursor.LastPrimaryBlob) < 0;
    }

    private static IdbRequestResult CursorResult(IdbCursorState cursor) => new(
        cursor.KeyOnly ? null : cursor.CurrentValueJson,
        cursor.CurrentIndexJson,
        cursor.CurrentPrimaryJson,
        null, cursor.Id, false);

    private IdbRequestResult PerformCursorWrite(IIdbStore store, IdbTransaction transaction, IdbCursorWriteOp op)
    {
        var cursor = transaction.Cursors[op.CursorId];
        var primaryBlob = cursor.CurrentPrimaryBlob!;
        var primaryJson = cursor.CurrentPrimaryJson!;
        if (op.ValueJson is null)
        {
            // Deleting never exhausts a cursor: the deleted row is
            // simply gone, so the next step positions past it. (An
            // exhausted cursor would make the standard
            // delete-then-continue iteration pattern throw.)
            store.DeleteRecord(cursor.StoreId, primaryBlob);
            foreach (var index in store.ListIndexes(cursor.StoreId))
                store.DeleteIndexEntriesForPrimary(index.Id, primaryBlob);
            return new IdbRequestResult(null, null, null, null, null, false);
        }
        var info = StoreInfo(store, transaction, cursor.StoreId);
        var primary = IdbKey.ParseCanonicalJson(primaryJson);
        var updated = StoreRecordForCursor(store, info, op.ValueJson, primary);
        var updatedBlob = IdbKey.ToSortBlob(updated);
        if (!updatedBlob.AsSpan().SequenceEqual(primaryBlob))
        {
            store.DeleteRecord(cursor.StoreId, primaryBlob);
            foreach (var index in store.ListIndexes(cursor.StoreId))
                store.DeleteIndexEntriesForPrimary(index.Id, primaryBlob);
        }
        store.PutRecord(cursor.StoreId, updatedBlob, updated.ToCanonicalJson(), op.ValueJson);
        MaintainIndexes(store, info, updatedBlob, updated.ToCanonicalJson(), op.ValueJson);
        return new IdbRequestResult(null, updated.ToCanonicalJson(), updated.ToCanonicalJson(), null, null, false);
    }

    private IdbKey StoreRecordForCursor(IIdbStore store, IdbStoreInfo info, string valueJson, IdbKey primary)
    {
        if (info.KeyPathJson is null) return primary;
        if (ExtractKey is null) throw new IdbRequestException("UnknownError", "The key extractor is not installed.");
        string? extractedJson;
        try { extractedJson = ExtractKey(valueJson, info.KeyPathJson); }
        catch (IdbJsException ex) { throw new IdbRequestException(ex.Name, ex.Message); }
        if (extractedJson is null) throw new IdbRequestException("DataError", "The value yields no key for the store's key path.");
        var extracted = ParseKey(extractedJson);
        if (IdbKey.Compare(extracted, primary) != 0)
            throw new IdbRequestException("DataError", "The cursor update changes the record's key.");
        return extracted;
    }

    private IdbStoreInfo StoreInfo(IIdbStore store, IdbTransaction transaction, long storeId) =>
        StoreInfoById(store, transaction.Connection.Record.DbName, storeId);

    private IdbStoreInfo StoreInfoById(IIdbStore store, string dbName, long storeId)
    {
        var info = store.ListStores(dbName).FirstOrDefault(s => s.Id == storeId);
        if (info is null) throw new IdbRequestException("NotFoundError", "The object store no longer exists.");
        return info;
    }

    /// <summary>Synchronous schema change inside the upgrade's
    /// SQLite transaction (create/delete/rename are sync in the
    /// spec). The bindings call this on the host-function thread;
    /// failures throw synchronously.</summary>
    public void ExecuteSchema(IdbTransaction transaction, IdbOperation operation)
    {
        if (transaction.Finished || transaction.Aborted)
            throw new IdbRequestException("InvalidStateError", "The upgrade transaction is finished.");
        if (transaction.Mode != IdbTransactionMode.VersionChange)
            throw new IdbRequestException("InvalidStateError", "Schema changes are only allowed in an upgrade transaction.");
        var store = Manager.GetStore(transaction.Connection.Record.Origin);
        switch (operation)
        {
            case IdbCreateStoreOp op: PerformCreateStore(store, transaction, op); break;
            case IdbDeleteStoreOp op: PerformDeleteStore(store, transaction, op); break;
            case IdbRenameStoreOp op: PerformRenameStore(store, transaction, op); break;
            case IdbCreateIndexOp op: PerformCreateIndex(store, transaction, op); break;
            case IdbDeleteIndexOp op: PerformDeleteIndex(store, transaction, op); break;
            case IdbRenameIndexOp op: PerformRenameIndex(store, transaction, op); break;
            default: throw new IdbRequestException("InvalidStateError", "Not a schema operation.");
        }
    }

    private void PerformCreateStore(IIdbStore store, IdbTransaction transaction, IdbCreateStoreOp op)
    {
        try { store.CreateStore(transaction.Connection.Record.DbName, op.Name, op.KeyPathJson, op.AutoIncrement); }
        catch (IdbConstraintException ex) { throw new IdbRequestException("ConstraintError", ex.Message); }
    }

    private void PerformDeleteStore(IIdbStore store, IdbTransaction transaction, IdbDeleteStoreOp op)
    {
        try { store.DeleteStore(transaction.Connection.Record.DbName, op.Name); }
        catch (IdbNotFoundException ex) { throw new IdbRequestException("NotFoundError", ex.Message); }
    }

    private void PerformRenameStore(IIdbStore store, IdbTransaction transaction, IdbRenameStoreOp op)
    {
        var dbName = transaction.Connection.Record.DbName;
        if (!store.ListStores(dbName).Any(s => s.Name == op.OldName))
            throw new IdbRequestException("NotFoundError", $"No object store named '{op.OldName}'.");
        try { store.RenameStore(dbName, op.OldName, op.NewName); }
        catch (IdbConstraintException ex) { throw new IdbRequestException("ConstraintError", ex.Message); }
    }

    private void PerformCreateIndex(IIdbStore store, IdbTransaction transaction, IdbCreateIndexOp op)
    {
        var dbName = transaction.Connection.Record.DbName;
        var storeInfo = store.ListStores(dbName).FirstOrDefault(s => s.Id == op.StoreId)
            ?? throw new IdbRequestException("NotFoundError", "The object store no longer exists.");
        IdbIndexInfo index;
        try { index = store.CreateIndex(op.StoreId, op.Name, op.KeyPathJson, op.Unique, op.MultiEntry); }
        catch (IdbConstraintException ex) { throw new IdbRequestException("ConstraintError", ex.Message); }
        var records = store.IterateRange(op.StoreId, null, false, null, false, descending: false, long.MaxValue);
        foreach (var record in records)
        {
            var keys = IndexKeysFor(storeInfo, index, record.ValueJson);
            if (op.Unique && keys.Count > 0)
            {
                foreach (var key in keys)
                {
                    var blob = IdbKey.ToSortBlob(key);
                    var existing = store.IterateIndexRange(index.Id, op.StoreId, blob, false, blob, false, descending: false, limit: 1);
                    if (existing.Count > 0)
                        throw new IdbRequestException("ConstraintError", $"The unique index '{op.Name}' already holds this value.");
                }
            }
            store.ReplaceIndexEntries(index.Id,
                IdbKey.ToSortBlob(IdbKey.ParseCanonicalJson(record.KeyJson)), record.KeyJson,
                keys.Select(k => (IdbKey.ToSortBlob(k), k.ToCanonicalJson())).ToList());
        }
    }

    private void PerformDeleteIndex(IIdbStore store, IdbTransaction transaction, IdbDeleteIndexOp op)
    {
        try { store.DeleteIndex(op.StoreId, op.Name); }
        catch (IdbNotFoundException ex) { throw new IdbRequestException("NotFoundError", ex.Message); }
    }

    private void PerformRenameIndex(IIdbStore store, IdbTransaction transaction, IdbRenameIndexOp op)
    {
        if (!store.ListIndexes(op.StoreId).Any(i => i.Name == op.OldName))
            throw new IdbRequestException("NotFoundError", $"No index named '{op.OldName}'.");
        try { store.RenameIndex(op.StoreId, op.OldName, op.NewName); }
        catch (IdbConstraintException ex) { throw new IdbRequestException("ConstraintError", ex.Message); }
    }
}

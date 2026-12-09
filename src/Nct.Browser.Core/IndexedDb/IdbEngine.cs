// IndexedDB 3 — transaction, request, cursor and open/delete
// state machines (pure .NET; the DomBindings partial owns every
// JS wrapper and does all JS<->C# conversion at the boundary).
//
// Model: every public method is called synchronously from a host
// function; every completion is delivered later, on a task the
// engine queues through queueTask (the page JsTaskScheduler).
// A transaction auto-commits when its request queue drains: after
// each completion task, an empty pending set queues a commit task,
// which commits only if still empty (requests placed from event
// listeners rejoin first). Error events are cancelable: a request
// failure aborts its transaction unless the error event was
// prevented (per "asynchronously execute a request").
//
// Writes of one readwrite/versionchange transaction run inside a
// single SQLite IMMEDIATE transaction, so abort is ROLLBACK and
// commit is COMMIT — atomicity without an undo log. Key-generator
// updates ride the same SQLite transaction. A second concurrent
// writer on the same file blocks on the busy timeout and then
// surfaces SQLITE_BUSY, mapped to UnknownError (named boundary).
using System.Text.Json;

namespace Nct.Browser.Core.IndexedDb;

public sealed class IdbRequestException(string name, string message) : Exception(message)
{
    public string Name { get; } = name;
}

/// <summary>Thrown across the script boundary carrying the JS
/// error's name and message (e.g. a DataError from converting a
/// value to a key, or a listener's exception).</summary>
public sealed class IdbJsException(string name, string message) : Exception(message)
{
    public string Name { get; } = name;
}

public enum IdbTransactionMode { ReadOnly, ReadWrite, VersionChange }

public sealed class IdbRange
{
    public byte[]? LowerBlob { get; init; }
    public string? LowerJson { get; init; }
    public bool LowerOpen { get; init; }
    public byte[]? UpperBlob { get; init; }
    public string? UpperJson { get; init; }
    public bool UpperOpen { get; init; }
}

/// <summary>One database connection's engine handle. The bindings
/// register it with the manager (for the versionchange protocol)
/// and unregister on close.</summary>
public sealed class IdbConnection
{
    public IdbConnectionRecord Record { get; }
    public bool Closed { get; set; }
    public IdbConnection(IdbConnectionRecord record) => Record = record;
}

public abstract record IdbOperation;
public sealed record IdbGetOp(long StoreId, long? IndexId, IdbKey Key) : IdbOperation;
public sealed record IdbGetAllOp(long StoreId, long? IndexId, IdbRange? Range, bool KeysOnly, bool Records, long Limit, bool Descending = false) : IdbOperation;
public sealed record IdbCountOp(long StoreId, long? IndexId, IdbRange? Range) : IdbOperation;
public sealed record IdbPutOp(long StoreId, string ValueJson, IdbKey? Key, bool Overwrite) : IdbOperation;
public sealed record IdbDeleteOp(long StoreId, IdbKey Key) : IdbOperation;
public sealed record IdbDeleteRangeOp(long StoreId, IdbRange? Range) : IdbOperation;
public sealed record IdbClearOp(long StoreId) : IdbOperation;
public sealed record IdbOpenCursorOp(long StoreId, long? IndexId, IdbRange? Range, string Direction, bool KeyOnly) : IdbOperation;
public sealed record IdbCursorStepOp(Guid CursorId, long? Count, IdbKey? Key, IdbKey? PrimaryKey) : IdbOperation;
public sealed record IdbCursorWriteOp(Guid CursorId, string? ValueJson) : IdbOperation;
public sealed record IdbCreateStoreOp(string Name, string? KeyPathJson, bool AutoIncrement) : IdbOperation;
public sealed record IdbDeleteStoreOp(string Name) : IdbOperation;
public sealed record IdbRenameStoreOp(string OldName, string NewName) : IdbOperation;
public sealed record IdbCreateIndexOp(long StoreId, string Name, string KeyPathJson, bool Unique, bool MultiEntry) : IdbOperation;
public sealed record IdbDeleteIndexOp(long StoreId, string Name) : IdbOperation;
public sealed record IdbRenameIndexOp(long StoreId, string OldName, string NewName) : IdbOperation;

public sealed record IdbRequestResult(
    string? ValueJson,
    string? KeyJson,
    string? PrimaryKeyJson,
    long? Count,
    Guid? CursorId,
    bool CursorExhausted);

public sealed class IdbRequestHandle
{
    public Guid Id { get; } = Guid.NewGuid();
    public IdbTransaction Transaction { get; }
    public IdbOperation Operation { get; }
    public object? Source { get; set; }
    public bool Done { get; set; }
    public bool IsCursor { get; set; }
    public IdbRequestHandle(IdbTransaction transaction, IdbOperation operation)
    {
        Transaction = transaction;
        Operation = operation;
    }
}

public sealed class IdbTransaction
{
    public IdbConnection Connection { get; }
    public IdbTransactionMode Mode { get; }
    public IReadOnlyList<string> Scope { get; }
    public bool Finished { get; set; }
    public bool Aborted { get; set; }
    public string? AbortName { get; set; }
    public string? AbortMessage { get; set; }
    internal int Pending;
    internal bool CommitQueued;
    internal readonly Dictionary<Guid, IdbCursorState> Cursors = new();
    public IdbTransaction(IdbConnection connection, IdbTransactionMode mode, IReadOnlyList<string> scope)
    {
        Connection = connection;
        Mode = mode;
        Scope = scope;
    }
}

public sealed class IdbCursorState
{
    public Guid Id { get; } = Guid.NewGuid();
    public long StoreId { get; init; }
    public long? IndexId { get; init; }
    public IdbRange? Range { get; set; }
    public string Direction { get; init; } = "next";
    public bool KeyOnly { get; init; }
    public bool Unique => Direction is "nextunique" or "prevunique";
    public bool Descending => Direction is "prev" or "prevunique";
    public byte[]? LastIndexBlob;
    public byte[]? LastPrimaryBlob;
    public bool Exhausted;
    public byte[]? CurrentIndexBlob;
    public byte[]? CurrentPrimaryBlob;
    public string? CurrentPrimaryJson;
    public string? CurrentIndexJson;
    public string? CurrentValueJson;
}

/// <summary>Completion delivered on an engine task: either a value
/// result, a cursor position, or a named failure. PreventedEvent
/// carries the bindings' report that the error event was
/// cancelDefaulted (filled in by the bindings before calling
/// back into AcknowledgeRequestError).</summary>
public sealed class IdbCompletion
{
    public IdbRequestHandle Request { get; }
    public IdbRequestResult? Result { get; }
    public string? ErrorName { get; }
    public string? ErrorMessage { get; }
    public bool EventPrevented { get; set; }
    public bool IsSuccess => ErrorName is null;
    public IdbCompletion(IdbRequestHandle request, IdbRequestResult? result)
    {
        Request = request;
        Result = result;
    }
    public IdbCompletion(IdbRequestHandle request, string errorName, string errorMessage)
    {
        Request = request;
        ErrorName = errorName;
        ErrorMessage = errorMessage;
    }
}

/// <summary>Completion and lifecycle events the bindings turn
/// into JS events. Raised on engine tasks (queueTask); the
/// bindings dispatch synchronously inside the callback.</summary>
public abstract record IdbEngineEvent;
public sealed record IdbCompletionEvent(IdbCompletion Completion) : IdbEngineEvent;
public sealed record IdbTransactionCompleteEvent(IdbTransaction Transaction) : IdbEngineEvent;
public sealed record IdbTransactionAbortEvent(IdbTransaction Transaction) : IdbEngineEvent;

/// <summary>One open() or deleteDatabase() operation's engine
/// state. The versionchange round-trip is bindings-driven:
/// NeedsVersionChange lists the connections the bindings must
/// dispatch versionchange at; the bindings report back through
/// ReportVersionChangeRound, then the engine re-drives.</summary>
public sealed class IdbOpenOperation
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Origin { get; }
    public string DbName { get; }
    public ulong? RequestedVersion { get; }
    public bool IsDelete { get; }
    internal int Phase;
    internal bool BlockedFired;
    internal ulong OldVersion;
    internal ulong NewVersion;
    internal IdbTransaction? UpgradeTransaction;
    internal bool Succeeded;
    public IdbOpenOperation(string origin, string dbName, ulong? requestedVersion, bool isDelete)
    {
        Origin = origin;
        DbName = dbName;
        RequestedVersion = requestedVersion;
        IsDelete = isDelete;
    }
}

public sealed partial class IdbEngine
{
    /// <summary>The manager can be retargeted after construction:
    /// the bindings install the engine before BindDocument assigns
    /// the session manager, and every operation resolves its store
    /// through this reference at call time.</summary>
    public IdbDatabaseManager Manager { get; set; }
    private readonly Action<Action> queueTask;
    private readonly Dictionary<Guid, IdbOpenOperation> opens = new();

    /// <summary>Raised on an engine task for every completion,
    /// commit and abort. The bindings dispatch the JS event
    /// synchronously, then call back into Acknowledge methods.</summary>
    public event Action<IdbEngineEvent>? EngineEvent;

    /// <summary>Raised on an engine task when connections must see
    /// versionchange (or delete's versionchange). The bindings
    /// dispatch the JS events, record closes, and call
    /// ReportVersionChangeRound.</summary>
    public event Action<IdbOpenOperation, IReadOnlyList<IdbConnectionRecord>, ulong, ulong?>? VersionChangeNeeded;

    /// <summary>Raised on an engine task when an open/delete waits
    /// on connections that did not close.</summary>
    public event Action<IdbOpenOperation>? OpenBlocked;

    /// <summary>Raised on an engine task to run the upgrade: the
    /// bindings fire upgradeneeded, run schema calls through this
    /// engine, then call CompleteUpgrade.</summary>
    public event Action<IdbOpenOperation, IdbTransaction, ulong, ulong>? UpgradeNeeded;

    /// <summary>Raised on an engine task when an open/delete
    /// finishes, carrying the connection (open) or null.</summary>
    public event Action<IdbOpenOperation, IdbConnection?, string?, string?>? OpenFinished;

    /// <summary>Extract a key from a tagged value tree by key
    /// path (canonical key JSON), or null when the value yields
    /// no key. Throws IdbJsException (DataError/SyntaxError) for
    /// invalid paths or unconvertible values. Implemented by the
    /// bindings in script, where property access lives.</summary>
    public Func<string, string?, string?>? ExtractKey { get; set; }

    /// <summary>Extract index keys (multiEntry aware): the list of
    /// canonical key JSONs a value contributes, possibly empty.
    /// Throws IdbJsException like ExtractKey.</summary>
    public Func<string, string, bool, IReadOnlyList<string>>? ExtractIndexKeys { get; set; }

    /// <summary>Inject a generated key into a clone by key path,
    /// returning the updated value JSON. Throws IdbJsException on
    /// failure (e.g. the path collides with a scalar).</summary>
    public Func<string, string, string, string>? InjectKey { get; set; }

    public IdbEngine(IdbDatabaseManager manager, Action<Action> queueTask)
    {
        Manager = manager;
        this.queueTask = queueTask;
    }

    private void Raise(IdbEngineEvent ev) => EngineEvent?.Invoke(ev);

    // ---- open / deleteDatabase ----

    public IdbOpenOperation BeginOpen(string origin, string dbName, ulong? requestedVersion)
    {
        var open = new IdbOpenOperation(origin, dbName, requestedVersion, isDelete: false);
        opens[open.Id] = open;
        queueTask(() => DriveOpen(open));
        return open;
    }

    public IdbOpenOperation BeginDelete(string origin, string dbName)
    {
        var open = new IdbOpenOperation(origin, dbName, null, isDelete: true);
        opens[open.Id] = open;
        queueTask(() => DriveOpen(open));
        return open;
    }

    public void CancelOpen(Guid id) => opens.Remove(id);

    /// <summary>The bindings closed a connection: re-drive any
    /// open/delete waiting on it.</summary>
    public void OnConnectionClosed()
    {
        foreach (var open in opens.Values.ToList())
        {
            if (open.Phase == 1 && !open.Succeeded)
                queueTask(() => DriveOpen(open));
        }
    }

    private void DriveOpen(IdbOpenOperation open)
    {
        if (!opens.ContainsKey(open.Id) || open.Succeeded) return;
        try
        {
            var store = Manager.GetStore(open.Origin);
            long current = store.GetDatabaseVersion(open.DbName);
            if (open.IsDelete)
            {
                if (current < 0) { FinishOpen(open, null, null, null); return; }
                open.OldVersion = (ulong)current;
                DriveVersionChange(open, (ulong)current, null);
                return;
            }
            if (open.RequestedVersion == 0) { FinishOpen(open, null, "TypeError", "The version must not be 0."); return; }
            if (current >= 0)
            {
                ulong cur = (ulong)current;
                if (open.RequestedVersion is { } rv && rv < cur)
                { FinishOpen(open, null, "VersionError", "The requested version is lower than the existing version."); return; }
                if (open.RequestedVersion is not { } rvEq || rvEq == cur)
                {
                    var record = Manager.RegisterConnection(open.Origin, open.DbName, cur);
                    FinishOpen(open, new IdbConnection(record), null, null);
                    return;
                }
                open.OldVersion = cur;
                open.NewVersion = open.RequestedVersion!.Value;
                DriveVersionChange(open, cur, open.NewVersion);
                return;
            }
            open.OldVersion = 0;
            open.NewVersion = open.RequestedVersion ?? 1;
            DriveVersionChange(open, 0, open.NewVersion);
        }
        catch (Exception ex) { FinishOpen(open, null, "UnknownError", ex.Message); }
    }

    private void DriveVersionChange(IdbOpenOperation open, ulong oldVersion, ulong? newVersion)
    {
        var waiting = Manager.OpenConnections(open.Origin, open.DbName);
        if (waiting.Count == 0)
        {
            if (open.IsDelete) { DeleteNow(open); return; }
            BeginUpgrade(open, oldVersion, open.NewVersion);
            return;
        }
        if (open.Phase == 0)
        {
            open.Phase = 1;
            foreach (var record in waiting) record.CloseRequested = true;
            VersionChangeNeeded?.Invoke(open, waiting, oldVersion, newVersion);
            return;
        }
        // Phase 2 means the upgrade already runs: stray re-drives
        // (a versionchange round reported after the upgrade began)
        // must not fire blocked — the barrier already cleared, and
        // the upgrade's own freshly registered connection is in the
        // waiting list by design.
        if (open.Phase != 1) return;
        if (!open.BlockedFired)
        {
            open.BlockedFired = true;
            OpenBlocked?.Invoke(open);
        }
    }

    /// <summary>The bindings finished dispatching versionchange
    /// at every listed connection (recording closes as they go):
    /// re-drive this operation.</summary>
    public void ReportVersionChangeRound(Guid openId)
    {
        if (opens.TryGetValue(openId, out var open) && !open.Succeeded)
            queueTask(() => DriveOpen(open));
    }

    private void DeleteNow(IdbOpenOperation open)
    {
        try
        {
            Manager.GetStore(open.Origin).DeleteDatabase(open.DbName);
            FinishOpen(open, null, null, null);
        }
        catch (Exception ex) { FinishOpen(open, null, "UnknownError", ex.Message); }
    }

    private void BeginUpgrade(IdbOpenOperation open, ulong oldVersion, ulong newVersion)
    {
        open.Phase = 2;
        var store = Manager.GetStore(open.Origin);
        store.BeginImmediate();
        if (store.GetDatabaseVersion(open.DbName) < 0) store.CreateDatabase(open.DbName, oldVersion);
        var record = Manager.RegisterConnection(open.Origin, open.DbName, newVersion);
        var connection = new IdbConnection(record);
        var transaction = new IdbTransaction(connection, IdbTransactionMode.VersionChange, []);
        transaction.Pending = 1;
        open.UpgradeTransaction = transaction;
        UpgradeNeeded?.Invoke(open, transaction, oldVersion, newVersion);
    }

    /// <summary>The bindings ran the upgradeneeded listeners:
    /// commit the upgrade (or roll it back on abort).</summary>
    public void CompleteUpgrade(Guid openId, bool abort, string? errorName, string? errorMessage)
    {
        if (!opens.TryGetValue(openId, out var open) || open.UpgradeTransaction is not { } transaction) return;
        queueTask(() =>
        {
            if (!opens.ContainsKey(open.Id) || open.Succeeded) return;
            var store = Manager.GetStore(open.Origin);
            IdbConnection? connection = null;
            string? name = null, message = null;
            try
            {
                if (abort)
                {
                    store.Rollback();
                    Manager.UnregisterConnection(transaction.Connection.Record.Id);
                    transaction.Connection.Record.Closed = true;
                    (name, message) = (errorName ?? "AbortError", errorMessage ?? "The upgrade transaction was aborted.");
                }
                else
                {
                    store.SetDatabaseVersion(open.DbName, open.NewVersion);
                    store.Commit();
                    transaction.Pending = 0;
                    transaction.Finished = true;
                    Manager.UnregisterConnection(transaction.Connection.Record.Id);
                    transaction.Connection.Record.Closed = true;
                    var record = Manager.RegisterConnection(open.Origin, open.DbName, open.NewVersion);
                    record.CloseRequested = false;
                    connection = new IdbConnection(record);
                }
            }
            catch (SqliteException ex) { (name, message) = ("UnknownError", ex.Message); }
            FinishOpen(open, connection, name, message);
        });
    }

    private void FinishOpen(IdbOpenOperation open, IdbConnection? connection, string? errorName, string? errorMessage)
    {
        open.Succeeded = true;
        opens.Remove(open.Id);
        OpenFinished?.Invoke(open, connection, errorName, errorMessage);
    }

    // ---- transactions ----

    public IdbTransaction BeginTransaction(IdbConnection connection, IReadOnlyList<string> scope, IdbTransactionMode mode)
    {
        if (connection.Closed) throw new IdbRequestException("InvalidStateError", "The connection is closed.");
        return new IdbTransaction(connection, mode, scope);
    }

    private readonly HashSet<IdbTransaction> BegunTransactions = new();

    public IdbRequestHandle Execute(IdbTransaction transaction, IdbOperation operation)
    {
        ValidatePlacement(transaction, operation);
        var request = new IdbRequestHandle(transaction, operation) { IsCursor = operation is IdbOpenCursorOp };
        transaction.Pending++;
        queueTask(() => RunOperation(request));
        return request;
    }

    private void ValidatePlacement(IdbTransaction transaction, IdbOperation operation)
    {
        if (transaction.Finished || transaction.Aborted)
            throw new IdbRequestException("TransactionInactiveError", "The transaction is finished.");
        if (transaction.Mode == IdbTransactionMode.ReadOnly && operation is not (
            IdbGetOp or IdbGetAllOp or IdbCountOp or IdbOpenCursorOp or IdbCursorStepOp))
            throw new IdbRequestException("ReadOnlyError", "A mutating operation was attempted in a read-only transaction.");
        if (operation is IdbCursorStepOp step)
        {
            if (!transaction.Cursors.TryGetValue(step.CursorId, out var cursor) || cursor.Exhausted)
                throw new IdbRequestException("InvalidStateError", "The cursor is finished.");
            return;
        }
        if (operation is IdbCursorWriteOp write)
        {
            if (!transaction.Cursors.TryGetValue(write.CursorId, out var cursor) || cursor.Exhausted || cursor.CurrentPrimaryBlob is null)
                throw new IdbRequestException("InvalidStateError", "The cursor is not positioned at a record.");
            return;
        }
        if (operation is IdbCreateStoreOp or IdbDeleteStoreOp or IdbRenameStoreOp or IdbCreateIndexOp or IdbDeleteIndexOp or IdbRenameIndexOp)
        {
            if (transaction.Mode != IdbTransactionMode.VersionChange)
                throw new IdbRequestException("InvalidStateError", "Schema changes are only allowed in an upgrade transaction.");
            return;
        }
        if (operation is IdbOpenCursorOp)
        {
            ValidateScope(transaction, operation);
            return;
        }
        if (operation is IdbGetOp or IdbGetAllOp or IdbCountOp or IdbPutOp or IdbDeleteOp or IdbDeleteRangeOp or IdbClearOp)
            ValidateScope(transaction, operation);
    }

    private void ValidateScope(IdbTransaction transaction, IdbOperation operation)
    {
        if (transaction.Mode == IdbTransactionMode.VersionChange) return;
        long storeId = operation switch
        {
            IdbGetOp o => o.StoreId,
            IdbGetAllOp o => o.StoreId,
            IdbCountOp o => o.StoreId,
            IdbPutOp o => o.StoreId,
            IdbDeleteOp o => o.StoreId,
            IdbDeleteRangeOp o => o.StoreId,
            IdbClearOp o => o.StoreId,
            IdbOpenCursorOp o => o.StoreId,
            _ => -1,
        };
        if (storeId < 0) return;
        var store = Manager.GetStore(transaction.Connection.Record.Origin);
        var names = store.ListStores(transaction.Connection.Record.DbName);
        var info = names.FirstOrDefault(s => s.Id == storeId);
        if (info is null || !transaction.Scope.Contains(info.Name))
            throw new IdbRequestException("NotFoundError", "The object store is not in this transaction's scope.");
    }

    private void RunOperation(IdbRequestHandle request)
    {
        var transaction = request.Transaction;
        if (transaction.Finished || transaction.Aborted)
        {
            Complete(request, null, "AbortError", "The transaction was aborted.");
            return;
        }
        // One SQLite write transaction per connection: a second
        // begun transaction cannot BEGIN while the first is open, and
        // promise continuations can nest inside dispatch (running a
        // later op before the earlier commit task). Defer the op
        // behind the owner's commit/abort instead of failing it.
        if (RequiresWrite(request.Operation)
            && BegunTransactions.Count > 0 && !BegunTransactions.Contains(transaction))
        {
            queueTask(() => RunOperation(request));
            return;
        }
        try
        {
            if (RequiresWrite(request.Operation) && transaction.Mode != IdbTransactionMode.ReadOnly)
                EnsureBegun(transaction);
            var result = Perform(request);
            Complete(request, result, null, null);
        }
        catch (IdbRequestException ex) { Complete(request, null, ex.Name, ex.Message); }
        catch (IdbJsException ex) { Complete(request, null, ex.Name, ex.Message); }
        catch (SqliteException ex) when (ex.Code == 5)
        { Complete(request, null, "UnknownError", "The database is busy: " + ex.Message); }
        catch (SqliteException ex) { Complete(request, null, "UnknownError", ex.Message); }
        catch (Exception ex) { Complete(request, null, "UnknownError", ex.Message); }
    }

    private static bool RequiresWrite(IdbOperation operation) => operation is not (
        IdbGetOp or IdbGetAllOp or IdbCountOp or IdbOpenCursorOp or IdbCursorStepOp);

    private void EnsureBegun(IdbTransaction transaction)
    {
        if (!BegunTransactions.Add(transaction)) return;
        try
        {
            Manager.GetStore(transaction.Connection.Record.Origin).BeginImmediate();
        }
        catch
        {
            BegunTransactions.Remove(transaction);
            throw;
        }
    }

    private void Complete(IdbRequestHandle request, IdbRequestResult? result, string? errorName, string? errorMessage)
    {
        // A cursor request stays pending across positions: it is
        // done only when the cursor exhausts or errors.
        request.Done = request.IsCursor
            ? (errorName is not null || result?.CursorExhausted == true)
            : errorName is null;
        var completion = errorName is null
            ? new IdbCompletion(request, result)
            : new IdbCompletion(request, errorName, errorMessage ?? "");
        queueTask(() => Raise(new IdbCompletionEvent(completion)));
    }

    /// <summary>The bindings dispatched the completion's JS event:
    /// dequeue it, aborting the transaction on an unprevented
    /// error, and arming auto-commit when the queue drains.</summary>
    public void Acknowledge(IdbCompletion completion)
    {
        var transaction = completion.Request.Transaction;
        if (transaction.Finished) return;
        if (!completion.IsSuccess && !completion.EventPrevented)
        {
            AbortTransaction(transaction, completion.ErrorName!, completion.ErrorMessage!);
            return;
        }
        transaction.Pending--;
        if (transaction.Pending <= 0 && transaction.Mode != IdbTransactionMode.VersionChange && !transaction.CommitQueued)
        {
            transaction.CommitQueued = true;
            queueTask(() => TryCommit(transaction));
        }
    }

    private void TryCommit(IdbTransaction transaction)
    {
        transaction.CommitQueued = false;
        if (transaction.Finished || transaction.Aborted || transaction.Pending > 0) return;
        try
        {
            if (BegunTransactions.Remove(transaction))
                Manager.GetStore(transaction.Connection.Record.Origin).Commit();
        }
        catch (SqliteException)
        {
            AbortTransaction(transaction, "UnknownError", "The transaction failed to commit.");
            return;
        }
        transaction.Finished = true;
        Raise(new IdbTransactionCompleteEvent(transaction));
    }

    /// <summary>Explicit commit(): an empty queue commits on the
    /// next task; requests placed meanwhile join first. A
    /// finished transaction cannot commit.</summary>
    public void Commit(IdbTransaction transaction)
    {
        if (transaction.Finished || transaction.Aborted)
            throw new IdbRequestException("TransactionInactiveError", "The transaction is finished.");
        if (transaction.Mode == IdbTransactionMode.VersionChange)
            throw new IdbRequestException("InvalidStateError", "An upgrade transaction cannot be committed explicitly.");
        if (!transaction.CommitQueued)
        {
            transaction.CommitQueued = true;
            queueTask(() => TryCommit(transaction));
        }
    }

    public void AbortTransaction(IdbTransaction transaction, string name, string message)
    {
        if (transaction.Finished) return;
        transaction.Finished = true;
        transaction.Aborted = true;
        transaction.AbortName = name;
        transaction.AbortMessage = message;
        try
        {
            if (BegunTransactions.Remove(transaction))
                Manager.GetStore(transaction.Connection.Record.Origin).Rollback();
        }
        catch (SqliteException) { }
        // The abort event fires as its own task (like every other
        // IDB event): abort() itself only marks and rolls back, so a
        // handler assigned right after the call still catches it.
        var ev = new IdbTransactionAbortEvent(transaction);
        queueTask(() => Raise(ev));
    }

    public void CloseConnection(IdbConnection connection)
    {
        if (connection.Closed) return;
        connection.Closed = true;
        connection.Record.Closed = true;
        Manager.UnregisterConnection(connection.Record.Id);
        OnConnectionClosed();
    }
}


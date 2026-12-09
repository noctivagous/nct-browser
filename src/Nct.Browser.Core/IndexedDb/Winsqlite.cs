// Minimal SQLite binding over the OS library (winsqlite3.dll on
// Windows, probed first; plain sqlite3 elsewhere). No NuGet
// dependency. Serialized threading (FULLMUTEX) plus one C# gate per
// open database make concurrent same-process connections safe; a
// 5 s busy timeout rides lock contention between connections
// (the versionchange protocol holds two connections on one file).
using System.Runtime.InteropServices;
using System.Text;

namespace Nct.Browser.Core.IndexedDb;

public static class Winsqlite
{
    private const int SQLITE_OPEN_READWRITE = 0x02;
    private const int SQLITE_OPEN_CREATE = 0x04;
    private const int SQLITE_OPEN_FULLMUTEX = 0x00010000;

    public const int SQLITE_OK = 0;
    public const int SQLITE_ROW = 100;
    public const int SQLITE_DONE = 101;
    public const int SQLITE_NULL = 5;

    private delegate int OpenV2Delegate(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    private delegate int CloseV2Delegate(IntPtr db);
    private delegate int BusyTimeoutDelegate(IntPtr db, int ms);
    private delegate IntPtr ErrmsgDelegate(IntPtr db);
    private delegate int ExecDelegate(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr errmsg);
    private delegate int PrepareV2Delegate(IntPtr db, byte[] sql, int nbytes, out IntPtr stmt, IntPtr tail);
    private delegate int StepDelegate(IntPtr stmt);
    private delegate int FinalizeDelegate(IntPtr stmt);
    private delegate int ResetDelegate(IntPtr stmt);
    private delegate int BindNullDelegate(IntPtr stmt, int index);
    private delegate int BindInt64Delegate(IntPtr stmt, int index, long value);
    private delegate int BindDoubleDelegate(IntPtr stmt, int index, double value);
    private delegate int BindTextDelegate(IntPtr stmt, int index, byte[] value, int nbytes, IntPtr destructor);
    private delegate int BindBlobDelegate(IntPtr stmt, int index, byte[] value, int nbytes, IntPtr destructor);
    private delegate int ColumnTypeDelegate(IntPtr stmt, int index);
    private delegate long ColumnInt64Delegate(IntPtr stmt, int index);
    private delegate double ColumnDoubleDelegate(IntPtr stmt, int index);
    private delegate IntPtr ColumnTextDelegate(IntPtr stmt, int index);
    private delegate IntPtr ColumnBlobDelegate(IntPtr stmt, int index);
    private delegate int ColumnBytesDelegate(IntPtr stmt, int index);
    private delegate long LastInsertRowidDelegate(IntPtr db);
    private delegate int ChangesDelegate(IntPtr db);
    private delegate int GetAutocommitDelegate(IntPtr db);
    private delegate void FreeDelegate(IntPtr ptr);

    private static readonly OpenV2Delegate sqlite3_open_v2 = null!;
    private static readonly CloseV2Delegate sqlite3_close_v2 = null!;
    private static readonly BusyTimeoutDelegate sqlite3_busy_timeout = null!;
    private static readonly ErrmsgDelegate sqlite3_errmsg = null!;
    private static readonly ExecDelegate sqlite3_exec = null!;
    private static readonly PrepareV2Delegate sqlite3_prepare_v2 = null!;
    private static readonly StepDelegate sqlite3_step = null!;
    private static readonly FinalizeDelegate sqlite3_finalize = null!;
    private static readonly ResetDelegate sqlite3_reset = null!;
    private static readonly BindNullDelegate sqlite3_bind_null = null!;
    private static readonly BindInt64Delegate sqlite3_bind_int64 = null!;
    private static readonly BindDoubleDelegate sqlite3_bind_double = null!;
    private static readonly BindTextDelegate sqlite3_bind_text = null!;
    private static readonly BindBlobDelegate sqlite3_bind_blob = null!;
    private static readonly ColumnTypeDelegate sqlite3_column_type = null!;
    private static readonly ColumnInt64Delegate sqlite3_column_int64 = null!;
    private static readonly ColumnDoubleDelegate sqlite3_column_double = null!;
    private static readonly ColumnTextDelegate sqlite3_column_text = null!;
    private static readonly ColumnBlobDelegate sqlite3_column_blob = null!;
    private static readonly ColumnBytesDelegate sqlite3_column_bytes = null!;
    private static readonly LastInsertRowidDelegate sqlite3_last_insert_rowid = null!;
    private static readonly ChangesDelegate sqlite3_changes = null!;
    private static readonly GetAutocommitDelegate sqlite3_get_autocommit = null!;
    private static readonly FreeDelegate sqlite3_free = null!;

    public static readonly bool IsAvailable;
    public static readonly string LibraryName;

    static Winsqlite()
    {
        foreach (var name in new[] { "winsqlite3", "sqlite3" })
        {
            if (!NativeLibrary.TryLoad(name, out var handle)) continue;
            try
            {
                sqlite3_open_v2 = Load<OpenV2Delegate>(handle, "sqlite3_open_v2");
                sqlite3_close_v2 = Load<CloseV2Delegate>(handle, "sqlite3_close_v2");
                sqlite3_busy_timeout = Load<BusyTimeoutDelegate>(handle, "sqlite3_busy_timeout");
                sqlite3_errmsg = Load<ErrmsgDelegate>(handle, "sqlite3_errmsg");
                sqlite3_exec = Load<ExecDelegate>(handle, "sqlite3_exec");
                sqlite3_prepare_v2 = Load<PrepareV2Delegate>(handle, "sqlite3_prepare_v2");
                sqlite3_step = Load<StepDelegate>(handle, "sqlite3_step");
                sqlite3_finalize = Load<FinalizeDelegate>(handle, "sqlite3_finalize");
                sqlite3_reset = Load<ResetDelegate>(handle, "sqlite3_reset");
                sqlite3_bind_null = Load<BindNullDelegate>(handle, "sqlite3_bind_null");
                sqlite3_bind_int64 = Load<BindInt64Delegate>(handle, "sqlite3_bind_int64");
                sqlite3_bind_double = Load<BindDoubleDelegate>(handle, "sqlite3_bind_double");
                sqlite3_bind_text = Load<BindTextDelegate>(handle, "sqlite3_bind_text");
                sqlite3_bind_blob = Load<BindBlobDelegate>(handle, "sqlite3_bind_blob");
                sqlite3_column_type = Load<ColumnTypeDelegate>(handle, "sqlite3_column_type");
                sqlite3_column_int64 = Load<ColumnInt64Delegate>(handle, "sqlite3_column_int64");
                sqlite3_column_double = Load<ColumnDoubleDelegate>(handle, "sqlite3_column_double");
                sqlite3_column_text = Load<ColumnTextDelegate>(handle, "sqlite3_column_text");
                sqlite3_column_blob = Load<ColumnBlobDelegate>(handle, "sqlite3_column_blob");
                sqlite3_column_bytes = Load<ColumnBytesDelegate>(handle, "sqlite3_column_bytes");
                sqlite3_last_insert_rowid = Load<LastInsertRowidDelegate>(handle, "sqlite3_last_insert_rowid");
                sqlite3_changes = Load<ChangesDelegate>(handle, "sqlite3_changes");
                sqlite3_get_autocommit = Load<GetAutocommitDelegate>(handle, "sqlite3_get_autocommit");
                sqlite3_free = Load<FreeDelegate>(handle, "sqlite3_free");
                LibraryName = name;
                IsAvailable = true;
                return;
            }
            catch (Exception) { NativeLibrary.Free(handle); }
        }
        LibraryName = "";
        IsAvailable = false;
    }

    private static T Load<T>(IntPtr handle, string export) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, export));

    public sealed class Database : IDisposable
    {
        private IntPtr db;
        private bool disposed;

        public Database(string path)
        {
            if (!IsAvailable) throw new NotSupportedException("No SQLite library (winsqlite3/sqlite3) is loadable on this machine.");
            var bytes = Encoding.UTF8.GetBytes(path + "\0");
            int rc = sqlite3_open_v2(bytes, out db, SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX, IntPtr.Zero);
            if (rc != SQLITE_OK) throw new SqliteException($"SQLite open failed for '{path}' (code {rc}).", rc);
            sqlite3_busy_timeout(db, 5000);
        }

        public void Exec(string sql)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int rc = sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, out var errmsg);
            string? message = errmsg != IntPtr.Zero ? Marshal.PtrToStringUTF8(errmsg) : null;
            if (errmsg != IntPtr.Zero) sqlite3_free(errmsg);
            if (rc != SQLITE_OK) throw new SqliteException($"SQLite exec failed ({rc}): {message ?? LastError()} :: {sql}", rc);
        }

        public Statement Prepare(string sql)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int rc = sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out var stmt, IntPtr.Zero);
            if (rc != SQLITE_OK) throw new SqliteException($"SQLite prepare failed ({rc}): {LastError()} :: {sql}", rc);
            return new Statement(this, stmt);
        }

        public string LastError() => Marshal.PtrToStringUTF8(sqlite3_errmsg(db)) ?? "";
        public long LastInsertRowId() => sqlite3_last_insert_rowid(db);
        public int Changes() => sqlite3_changes(db);
        public bool Autocommit => sqlite3_get_autocommit(db) != 0;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (db != IntPtr.Zero) sqlite3_close_v2(db);
            db = IntPtr.Zero;
            GC.SuppressFinalize(this);
        }
    }

    public sealed class Statement : IDisposable
    {
        private readonly Database db;
        private IntPtr stmt;
        private bool disposed;

        internal Statement(Database db, IntPtr stmt)
        {
            this.db = db;
            this.stmt = stmt;
        }

        public void BindNull(int index) => Check(sqlite3_bind_null(stmt, index), "bind_null");
        public void BindInt64(int index, long value) => Check(sqlite3_bind_int64(stmt, index, value), "bind_int64");
        public void BindDouble(int index, double value) => Check(sqlite3_bind_double(stmt, index, value), "bind_double");

        public void BindText(int index, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Check(sqlite3_bind_text(stmt, index, bytes, bytes.Length, new IntPtr(-1)), "bind_text");
        }

        public void BindBlob(int index, byte[] value)
        {
            ArgumentNullException.ThrowIfNull(value);
            Check(sqlite3_bind_blob(stmt, index, value, value.Length, new IntPtr(-1)), "bind_blob");
        }

        /// <summary>Runs one step: true for a row, false for done.</summary>
        public bool Step()
        {
            int rc = sqlite3_step(stmt);
            if (rc == SQLITE_ROW) return true;
            if (rc == SQLITE_DONE) return false;
            throw new SqliteException($"SQLite step failed ({rc}): {db.LastError()}", rc);
        }

        public void Reset() => Check(sqlite3_reset(stmt), "reset");

        public int ColumnType(int index) => sqlite3_column_type(stmt, index);
        public long ColumnInt64(int index) => sqlite3_column_int64(stmt, index);
        public double ColumnDouble(int index) => sqlite3_column_double(stmt, index);

        public string ColumnText(int index)
        {
            var ptr = sqlite3_column_text(stmt, index);
            if (ptr == IntPtr.Zero) return "";
            int bytes = sqlite3_column_bytes(stmt, index);
            var buffer = new byte[bytes];
            Marshal.Copy(ptr, buffer, 0, bytes);
            return Encoding.UTF8.GetString(buffer);
        }

        public byte[] ColumnBlob(int index)
        {
            var ptr = sqlite3_column_blob(stmt, index);
            int bytes = sqlite3_column_bytes(stmt, index);
            if (ptr == IntPtr.Zero || bytes == 0) return [];
            var buffer = new byte[bytes];
            Marshal.Copy(ptr, buffer, 0, bytes);
            return buffer;
        }

        private void Check(int rc, string op)
        {
            if (rc != SQLITE_OK) throw new SqliteException($"SQLite {op} failed ({rc}): {db.LastError()}", rc);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
            stmt = IntPtr.Zero;
            GC.SuppressFinalize(this);
        }
    }
}

public sealed class SqliteException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}

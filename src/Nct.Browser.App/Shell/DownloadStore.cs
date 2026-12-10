using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Nct.Browser.App.Shell;

internal enum DownloadState { Active, Canceled, Completed, Blocked, Failed }
internal sealed record DownloadRecord(Guid Id, string SourceUrl, string FilePath, string TemporaryPath,
    DownloadState State, long Received, long? Total, string? Validator, bool CanResume,
    DateTimeOffset StartedAt, string? Error = null);

/// <summary>Durable download records in the profile's SQLite database.</summary>
internal sealed class DownloadStore(ProfileStore profile)
{
    private readonly object gate = new();

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(profile.Root);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = profile.HistoryPath, Pooling = false }.ToString());
        db.Open();
        using var create = db.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS downloads (id TEXT PRIMARY KEY, record TEXT NOT NULL)";
        create.ExecuteNonQuery();
        return db;
    }

    public void Write(DownloadRecord record)
    {
        lock (gate)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO downloads(id,record) VALUES ($id,$record) ON CONFLICT(id) DO UPDATE SET record=excluded.record";
            command.Parameters.AddWithValue("$id", record.Id.ToString("D"));
            command.Parameters.AddWithValue("$record", JsonSerializer.Serialize(record));
            command.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<DownloadRecord> Read()
    {
        lock (gate)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT record FROM downloads";
            using var reader = command.ExecuteReader();
            var records = new List<DownloadRecord>();
            while (reader.Read())
            {
                try { if (JsonSerializer.Deserialize<DownloadRecord>(reader.GetString(0)) is { } record) records.Add(record); }
                catch (JsonException ex) { Nct.Browser.Core.Debug.BrowserDebugLog.LogException("downloads", ex); }
            }
            return records.OrderByDescending(record => record.StartedAt).ToArray();
        }
    }
}

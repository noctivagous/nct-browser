using Microsoft.Data.Sqlite;

namespace Nct.Browser.App.Shell;

internal sealed record HistoryVisit(string Url, string Title, DateTimeOffset VisitedAt);

/// <summary>Profile-local browsing history, separate from session navigation.</summary>
internal sealed class HistoryStore(ProfileStore profile)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool initialized;

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(profile.Root);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = profile.HistoryPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        connection.Open();
        if (!initialized)
        {
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS visits (id INTEGER PRIMARY KEY, url TEXT NOT NULL, title TEXT NOT NULL, visited_utc INTEGER NOT NULL); CREATE INDEX IF NOT EXISTS visits_time ON visits(visited_utc DESC, id DESC); CREATE TABLE IF NOT EXISTS omnibox_entries (input TEXT PRIMARY KEY, submitted_utc INTEGER NOT NULL);";
            create.ExecuteNonQuery();
            initialized = true;
        }
        return connection;
    }

    public async Task RecordAsync(HistoryVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        if (!Uri.TryCreate(visit.Url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                using var db = Open();
                using var insert = db.CreateCommand();
                insert.CommandText = "INSERT INTO visits(url, title, visited_utc) VALUES ($url, $title, $time)";
                insert.Parameters.AddWithValue("$url", visit.Url);
                insert.Parameters.AddWithValue("$title", visit.Title);
                insert.Parameters.AddWithValue("$time", visit.VisitedAt.ToUnixTimeMilliseconds());
                insert.ExecuteNonQuery();
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<HistoryVisit>> SearchAsync(string query, int limit = 100)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run<IReadOnlyList<HistoryVisit>>(() =>
            {
                using var db = Open();
                using var command = db.CreateCommand();
                command.CommandText = "SELECT url, title, visited_utc FROM visits WHERE instr(lower(url), lower($query)) > 0 OR instr(lower(title), lower($query)) > 0 ORDER BY visited_utc DESC, id DESC LIMIT $limit";
                command.Parameters.AddWithValue("$query", query);
                command.Parameters.AddWithValue("$limit", limit);
                using var reader = command.ExecuteReader();
                var result = new List<HistoryVisit>();
                while (reader.Read()) result.Add(new HistoryVisit(reader.GetString(0), reader.GetString(1), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2))));
                return result;
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<bool> HasHostAsync(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                using var db = Open();
                using var command = db.CreateCommand();
                command.CommandText = "SELECT DISTINCT url FROM visits";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    if (Uri.TryCreate(reader.GetString(0), UriKind.Absolute, out var uri) && uri.IdnHost.Equals(host, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<HistoryVisit>> TopSitesAsync(int limit = 8)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run<IReadOnlyList<HistoryVisit>>(() =>
            {
                using var db = Open();
                using var command = db.CreateCommand();
                command.CommandText = "SELECT url, title, visited_utc FROM visits ORDER BY visited_utc DESC, id DESC";
                using var reader = command.ExecuteReader();
                var hosts = new Dictionary<string, (HistoryVisit Latest, int Count)>(StringComparer.OrdinalIgnoreCase);
                while (reader.Read())
                {
                    var url = reader.GetString(0);
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) continue;
                    if (hosts.TryGetValue(uri.IdnHost, out var existing)) hosts[uri.IdnHost] = (existing.Latest, existing.Count + 1);
                    else hosts[uri.IdnHost] = (new HistoryVisit(url, reader.GetString(1), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2))), 1);
                }
                return hosts.Values.OrderByDescending(value => value.Count).ThenByDescending(value => value.Latest.VisitedAt)
                    .Take(limit).Select(value => value.Latest).ToArray();
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task ClearAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() => { using var db = Open(); using var command = db.CreateCommand(); command.CommandText = "DELETE FROM visits"; command.ExecuteNonQuery(); }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task RecordOmniboxEntryAsync(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                using var db = Open();
                using var command = db.CreateCommand();
                command.CommandText = "INSERT INTO omnibox_entries(input, submitted_utc) VALUES ($input, MAX($time, COALESCE((SELECT MAX(submitted_utc) + 1 FROM omnibox_entries), $time))) ON CONFLICT(input) DO UPDATE SET submitted_utc = excluded.submitted_utc";
                command.Parameters.AddWithValue("$input", input.Trim());
                command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                command.ExecuteNonQuery();
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<string>> GetOmniboxEntriesAsync(int limit = 8)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run<IReadOnlyList<string>>(() =>
            {
                using var db = Open();
                using var command = db.CreateCommand();
                command.CommandText = "SELECT input FROM omnibox_entries ORDER BY submitted_utc DESC, rowid DESC LIMIT $limit";
                command.Parameters.AddWithValue("$limit", limit);
                using var reader = command.ExecuteReader();
                var entries = new List<string>();
                while (reader.Read()) entries.Add(reader.GetString(0));
                return entries;
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task DeleteOmniboxEntryAsync(string? input = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                using var db = Open();
                using var command = db.CreateCommand();
                command.CommandText = input is null ? "DELETE FROM omnibox_entries" : "DELETE FROM omnibox_entries WHERE input = $input";
                if (input is not null) command.Parameters.AddWithValue("$input", input);
                command.ExecuteNonQuery();
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }
}

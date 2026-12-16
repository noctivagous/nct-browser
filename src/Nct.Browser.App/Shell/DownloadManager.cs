using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Nct.Browser.Core;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App.Shell;

/// <summary>Owns streaming downloads independently of the originating tab.</summary>
internal sealed class DownloadManager
{
    private static readonly HashSet<string> RiskyExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jse", ".scr", ".com", ".lnk", ".dll", ".jar", ".iso" };
    private readonly DownloadStore store;
    private readonly PageFetcher fetcher;
    private readonly Func<string> downloadFolder;
    private readonly Func<string>? riskyFileBehavior;
    private readonly ConcurrentDictionary<Guid, DownloadRecord> records = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> operations = new();
    public event Action<DownloadRecord>? Changed;

    public DownloadManager(DownloadStore store, PageFetcher fetcher, Func<string> downloadFolder, Func<string>? riskyFileBehavior = null)
    {
        this.store = store;
        this.fetcher = fetcher;
        this.downloadFolder = downloadFolder;
        this.riskyFileBehavior = riskyFileBehavior;
        IReadOnlyList<DownloadRecord> savedRecords;
        try { savedRecords = store.Read(); }
        catch (Exception ex) { BrowserDebugLog.LogException("downloads", ex); savedRecords = []; }
        foreach (var saved in savedRecords)
        {
            var record = saved.State == DownloadState.Active ? saved with
            {
                State = DownloadState.Canceled,
                Received = File.Exists(saved.TemporaryPath) ? new FileInfo(saved.TemporaryPath).Length : saved.Received,
                Error = "Interrupted by restart."
            } : saved;
            records[record.Id] = record;
            if (record != saved) store.Write(record);
        }
    }

    public IReadOnlyList<DownloadRecord> Records => records.Values.OrderByDescending(record => record.StartedAt).ToArray();

    /// <summary>Called by PageFetcher on the navigation thread; ownership transfers on success.</summary>
    public bool AcceptNavigation(Uri uri, HttpResponseMessage response, bool rawResponse)
    {
        StartResponse(uri, response, null, rawResponse);
        return true;
    }

    public async Task StartAsync(Uri uri, string? suggestedFileName = null, CancellationToken cancellationToken = default)
    {
        var response = await fetcher.OpenDownloadAsync(uri, cancellationToken: cancellationToken);
        try
        {
            response.EnsureSuccessStatusCode();
            StartResponse(uri, response, suggestedFileName, true);
        }
        catch { response.Dispose(); throw; }
    }

    private void StartResponse(Uri uri, HttpResponseMessage response, string? suggested, bool rawResponse)
    {
        var encodings = rawResponse ? response.Content.Headers.ContentEncoding.Where(e => !e.Equals("identity", StringComparison.OrdinalIgnoreCase)).ToArray() : [];
        if (encodings.Any(e => !PageFetcher.IsSupportedContentEncoding(e))) throw new InvalidDataException("Unsupported download content encoding.");
        var directory = Path.GetFullPath(downloadFolder());
        Directory.CreateDirectory(directory);
        var id = Guid.NewGuid();
        var name = SafeFileName(response.Content.Headers.ContentDisposition?.FileNameStar ??
            response.Content.Headers.ContentDisposition?.FileName ?? suggested ?? Path.GetFileName(uri.LocalPath));
        var target = AvailablePath(directory, name);
        var temporary = Path.Combine(directory, $".nct-{id:N}.part");
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 81920, FileOptions.Asynchronous);
        var validator = GetValidator(response);
        var record = new DownloadRecord(id, uri.AbsoluteUri, target, temporary, DownloadState.Active, 0,
            encodings.Length == 0 ? response.Content.Headers.ContentLength : null, validator, rawResponse && encodings.Length == 0 && validator is not null, DateTimeOffset.UtcNow);
        var cancellation = new CancellationTokenSource();
        try
        {
            store.Write(record);
            records[id] = record;
            if (!operations.TryAdd(id, cancellation)) throw new InvalidOperationException("Download already exists.");
            Notify(record);
            _ = TransferAsync(record, response, output, cancellation, encodings);
        }
        catch
        {
            cancellation.Dispose();
            output.Dispose();
            try { File.Delete(temporary); } catch (IOException) { }
            throw;
        }
    }

    public void Cancel(Guid id)
    {
        if (operations.TryGetValue(id, out var cancellation))
            try { cancellation.Cancel(); } catch (ObjectDisposedException) { }
    }

    public async Task ResumeAsync(Guid id)
    {
        if (!records.TryGetValue(id, out var record) || record.State is not (DownloadState.Canceled or DownloadState.Failed) ||
            !record.CanResume || record.Validator is null) throw new InvalidOperationException("This download cannot be resumed.");
        if (!File.Exists(record.TemporaryPath)) throw new FileNotFoundException("The partial download is missing.");
        var offset = new FileInfo(record.TemporaryPath).Length;
        if (offset <= 0) throw new InvalidOperationException("There is no partial data to resume.");
        var cancellation = new CancellationTokenSource();
        if (!operations.TryAdd(id, cancellation)) { cancellation.Dispose(); throw new InvalidOperationException("Download is already active."); }
        HttpResponseMessage? response = null;
        try
        {
            record = record with { State = DownloadState.Active, Received = offset, Error = null };
            Publish(record);
            response = await fetcher.OpenDownloadAsync(new Uri(record.SourceUrl), offset, record.Validator, cancellation.Token);
            if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != offset ||
                GetValidator(response) != record.Validator || response.Content.Headers.ContentEncoding.Any(e => !e.Equals("identity", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("The server did not provide a matching resumable response; the partial file was kept.");
            var total = response.Content.Headers.ContentRange?.Length;
            if (record.Total is { } previousTotal && total is { } newTotal && previousTotal != newTotal)
                throw new IOException("The remote file changed; the partial file was kept.");
            var output = new FileStream(record.TemporaryPath, FileMode.Open, FileAccess.Write, FileShare.Read, 81920, FileOptions.Asynchronous);
            output.Position = offset;
            record = record with { Total = total ?? record.Total };
            _ = TransferAsync(record, response, output, cancellation, []);
            response = null;
        }
        catch (Exception ex)
        {
            response?.Dispose();
            operations.TryRemove(id, out _);
            cancellation.Dispose();
            Publish(record with { State = ex is OperationCanceledException ? DownloadState.Canceled : DownloadState.Failed, Error = ex.Message });
        }
    }

    public void KeepBlocked(Guid id)
    {
        if (!records.TryGetValue(id, out var record) || record.State != DownloadState.Blocked)
            throw new InvalidOperationException("This download is not blocked.");
        var destination = MoveToAvailablePath(record.TemporaryPath, record.FilePath);
        Publish(record with { FilePath = destination, State = DownloadState.Completed, Error = null });
    }

    private async Task TransferAsync(DownloadRecord record, HttpResponseMessage response, FileStream output, CancellationTokenSource cancellation, IReadOnlyList<string> encodings)
    {
        var finished = false;
        try
        {
            using (response)
            await using (output)
            {
                await using var rawInput = await response.Content.ReadAsStreamAsync(cancellation.Token);
                Stream input = rawInput;
                foreach (var encoding in encodings.Reverse()) input = PageFetcher.WrapContentDecoder(input, encoding);
                await using var decodedInput = input;
                var buffer = new byte[81920];
                var timer = Stopwatch.StartNew();
                int count;
                while ((count = await input.ReadAsync(buffer, cancellation.Token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellation.Token);
                    record = record with { Received = record.Received + count };
                    if (timer.ElapsedMilliseconds >= 500) { Publish(record); timer.Restart(); }
                }
                await output.FlushAsync(cancellation.Token);
                if (record.Total is { } total && record.Received != total) throw new IOException("Download ended before the expected length was received.");
                finished = true;
            }
        }
        catch (Exception ex)
        {
            finished = false;
            record = record with { State = ex is OperationCanceledException ? DownloadState.Canceled : DownloadState.Failed, Error = ex.Message };
        }
        finally { operations.TryRemove(record.Id, out _); cancellation.Dispose(); }
        try
        {
            if (finished)
            {
                if (RiskyExtensions.Contains(Path.GetExtension(record.FilePath)) && riskyFileBehavior?.Invoke() != "allow")
                    record = record with { State = DownloadState.Blocked, Error = "This file type can run software. Keep it only if you trust its source." };
                else record = record with { FilePath = MoveToAvailablePath(record.TemporaryPath, record.FilePath), State = DownloadState.Completed };
            }
            Publish(record);
        }
        catch (Exception ex)
        {
            try { Publish(record with { State = DownloadState.Failed, Error = ex.Message }); }
            catch (Exception saveError) { BrowserDebugLog.LogException("downloads", saveError); }
        }
    }

    private void Publish(DownloadRecord record) { store.Write(record); records[record.Id] = record; Notify(record); }
    private void Notify(DownloadRecord record) { try { Changed?.Invoke(record); } catch (Exception ex) { BrowserDebugLog.LogException("downloads", ex); } }

    private static string? GetValidator(HttpResponseMessage response)
    {
        if (response.Headers.ETag is { IsWeak: false } tag) return tag.ToString();
        return response.Content.Headers.LastModified?.ToUniversalTime().ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static string SafeFileName(string? candidate)
    {
        var name = (candidate ?? "").Trim().Trim('"').Replace('\\', '/').Split('/').LastOrDefault() ?? "";
        try { name = Uri.UnescapeDataString(name); } catch (UriFormatException) { }
        name = new string(name.Select(ch => char.IsControl(ch) || Path.GetInvalidFileNameChars().Contains(ch) || ch is '/' or '\\' ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        if (name.Length > 180) name = Path.GetFileNameWithoutExtension(name)[..Math.Min(150, Path.GetFileNameWithoutExtension(name).Length)] + Path.GetExtension(name)[..Math.Min(30, Path.GetExtension(name).Length)];
        var stem = Path.GetFileNameWithoutExtension(name);
        if (name.Length == 0 || name is "." or "..") name = "download";
        else if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem, StringComparer.OrdinalIgnoreCase)) name = "_" + name;
        return name;
    }

    private static string AvailablePath(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        for (var i = 1; File.Exists(path) || Directory.Exists(path); i++)
            path = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        return path;
    }

    private static string MoveToAvailablePath(string temporary, string target)
    {
        for (var attempt = 0; attempt < 10000; attempt++)
        {
            var destination = AvailablePath(Path.GetDirectoryName(target)!, Path.GetFileName(target));
            try { File.Move(temporary, destination, false); return destination; }
            catch (IOException) when (File.Exists(destination) || Directory.Exists(destination)) { }
        }
        throw new IOException("Could not select a unique download filename.");
    }
}

namespace Nct.Browser.Core.Debug;

/// <summary>
/// The browser's own debug log: a timestamped, categorised line stream kept in
/// a ring buffer in memory and appended to a file, so both the in-app debug
/// server and an operator with shell access can read what the live process
/// did. File path: the NCT_BROWSER_LOG environment variable, else
/// %LOCALAPPDATA%\NctBrowser\debug.log. Logging never throws.
/// </summary>
public static class BrowserDebugLog
{
    private static readonly object gate = new();
    private static readonly Queue<string> ring = new();
    private const int RingCapacity = 2000;
    private static string? filePath;

    public static string FilePath
    {
        get
        {
            if (filePath is not null) return filePath;
            var fromEnv = Environment.GetEnvironmentVariable("NCT_BROWSER_LOG");
            filePath = !string.IsNullOrEmpty(fromEnv)
                ? fromEnv
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NctBrowser", "debug.log");
            return filePath;
        }
    }

    public static void Log(string category, string message)
    {
        var line = $"{DateTimeOffset.Now:HH:mm:ss.fff} [{category}] {message}";
        lock (gate)
        {
            ring.Enqueue(line);
            while (ring.Count > RingCapacity) ring.Dequeue();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch { /* the log must never take the browser down */ }
        }
    }

    public static void LogException(string category, Exception exception) =>
        Log(category, $"{exception.GetType().Name}: {exception.Message}\n{exception.StackTrace}");

    /// <summary>The most recent lines, oldest first.</summary>
    public static IReadOnlyList<string> Tail(int count = 200)
    {
        lock (gate) return ring.Skip(Math.Max(0, ring.Count - count)).ToArray();
    }

    public static void Clear()
    {
        lock (gate)
        {
            ring.Clear();
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        }
    }
}

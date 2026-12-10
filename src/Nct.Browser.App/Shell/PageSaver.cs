namespace Nct.Browser.App.Shell;

/// <summary>File naming and text extraction for saving pages.
/// Rendering to PDF happens in the shell view, which owns the paint surface.</summary>
internal static class PageSaver
{
    public static string FileNameFor(Uri uri, string extension)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (string.IsNullOrEmpty(extension)) throw new ArgumentException("An extension is required.", nameof(extension));
        var stem = uri.Host + uri.AbsolutePath.TrimEnd('/').Replace('/', '-');
        if (stem.Length == 0) stem = "page";
        return DownloadManager.SafeFileName(stem) + extension;
    }

    public static string BuildText(IEnumerable<(string NodeId, string Text)> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        var lines = new List<string>();
        foreach (var (_, text) in nodes)
        {
            var line = string.Join(' ', text.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
            if (line.Length > 0) lines.Add(line);
        }
        return string.Join('\n', lines);
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Nct.Browser.Core.Lexbor;
using Nct.Layout.Browser;

namespace Nct.Browser.App.Shell;

/// <summary>A null URL denotes a folder; null parent denotes the root.</summary>
internal sealed record BookmarkItem(Guid Id, Guid? ParentId, string Title, string? Url);
internal sealed record BookmarkFile(int Version, List<BookmarkItem> Items);

/// <summary>Profile bookmarks, stored atomically and shared by shell surfaces.</summary>
internal sealed class BookmarkStore(ProfileStore profile)
{
    private readonly object gate = new();

    public IReadOnlyList<BookmarkItem> Read()
    {
        lock (gate) return Load().ToArray();
    }

    public BookmarkItem? FindUrl(string url) => Read().FirstOrDefault(item =>
        item.Url is not null && string.Equals(item.Url, url, StringComparison.Ordinal));

    public IReadOnlyList<BookmarkItem> Search(string text) => Read().Where(item => item.Url is not null &&
        (item.Title.Contains(text, StringComparison.OrdinalIgnoreCase) || item.Url.Contains(text, StringComparison.OrdinalIgnoreCase))).ToArray();

    public bool HasHost(string host) => Read().Any(item => item.Url is not null &&
        Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) && uri.IdnHost.Equals(host, StringComparison.OrdinalIgnoreCase));

    public BookmarkItem Add(Guid? parentId, string title, string? url)
    {
        lock (gate)
        {
            var items = Load();
            var item = new BookmarkItem(Guid.NewGuid(), parentId, title.Trim(), url?.Trim());
            items.Add(item);
            Save(items);
            return item;
        }
    }

    public void Update(Guid id, Guid? parentId, string title, string? url)
    {
        lock (gate)
        {
            var items = Load();
            var index = items.FindIndex(item => item.Id == id);
            if (index < 0) throw new ArgumentException("Bookmark no longer exists.", nameof(id));
            if ((items[index].Url is null) != (url is null)) throw new ArgumentException("Cannot convert a folder into a bookmark or vice versa.");
            items[index] = items[index] with { ParentId = parentId, Title = title.Trim(), Url = url?.Trim() };
            Save(items);
        }
    }

    public void Remove(Guid id)
    {
        lock (gate)
        {
            var items = Load();
            if (!items.Any(item => item.Id == id)) return;
            var removed = new HashSet<Guid> { id };
            while (true)
            {
                var before = removed.Count;
                foreach (var item in items)
                    if (item.ParentId is { } parent && removed.Contains(parent)) removed.Add(item.Id);
                if (removed.Count == before) break;
            }
            items.RemoveAll(item => removed.Contains(item.Id));
            Save(items);
        }
    }

    private List<BookmarkItem> Load()
    {
        if (!File.Exists(profile.BookmarksPath)) return [];
        try
        {
            var file = JsonSerializer.Deserialize<BookmarkFile>(File.ReadAllText(profile.BookmarksPath));
            if (file is null || file.Version != 1 || file.Items is null) throw new InvalidDataException("Unrecognized bookmark file.");
            Validate(file.Items);
            return file.Items;
        }
        catch (JsonException ex) { throw new InvalidDataException("Bookmark file is unreadable; it was left unchanged.", ex); }
    }

    private static void Validate(List<BookmarkItem> items)
    {
        var index = new Dictionary<Guid, BookmarkItem>();
        foreach (var item in items)
        {
            if (item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Title) ||
                (item.Url is not null && !Uri.TryCreate(item.Url, UriKind.Absolute, out _)) || !index.TryAdd(item.Id, item))
                throw new InvalidDataException("Invalid bookmark entry.");
        }
        foreach (var item in items)
        {
            var seen = new HashSet<Guid> { item.Id };
            var parent = item.ParentId;
            while (parent is { } parentId)
            {
                if (!seen.Add(parentId) || !index.TryGetValue(parentId, out var folder) || folder.Url is not null)
                    throw new InvalidDataException("Invalid bookmark folder hierarchy.");
                parent = folder.ParentId;
            }
        }
    }

    private void Save(List<BookmarkItem> items)
    {
        Validate(items);
        Directory.CreateDirectory(profile.Root);
        var temp = profile.BookmarksPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new BookmarkFile(1, items)));
            File.Move(temp, profile.BookmarksPath, true);
        }
        finally { try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    public string ExportHtml()
    {
        var items = Read();
        var html = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n");
        void Emit(Guid? parent, int depth)
        {
            var indent = new string(' ', depth * 4);
            html.Append(indent).Append("<DL><p>\n");
            foreach (var item in items.Where(item => item.ParentId == parent))
            {
                html.Append(indent).Append("    <DT>");
                if (item.Url is null)
                {
                    html.Append("<H3>").Append(WebUtility.HtmlEncode(item.Title)).Append("</H3>\n");
                    Emit(item.Id, depth + 1);
                }
                else html.Append("<A HREF=\"").Append(WebUtility.HtmlEncode(item.Url)).Append("\">")
                    .Append(WebUtility.HtmlEncode(item.Title)).Append("</A>\n");
            }
            html.Append(indent).Append("</DL><p>\n");
        }
        Emit(null, 0);
        return html.ToString();
    }

    public int ImportHtml(byte[] html)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (html.Length > 20 * 1024 * 1024) throw new InvalidDataException("Bookmark file is too large.");
        var parsed = new LexborHtmlParser().Parse(html, null);
        var root = FindList(parsed.Nodes) ?? throw new InvalidDataException("No bookmark list found in the HTML file.");
        lock (gate)
        {
            var items = Load();
            var before = items.Count;
            Guid? pending = null;
            Walk(root.Children ?? [], null, ref pending, 0);
            Save(items);
            return items.Count - before;

            void Walk(IReadOnlyList<ImportedHtmlNode> nodes, Guid? parent, ref Guid? pendingFolder, int depth)
            {
                if (depth > 100) throw new InvalidDataException("Bookmark folders are nested too deeply.");
                foreach (var node in nodes)
                {
                    var name = node.Name?.ToLowerInvariant();
                    if (name == "h3")
                    {
                        var title = TextOf(node).Trim();
                        if (title.Length == 0) title = "Untitled folder";
                        var folder = new BookmarkItem(Guid.NewGuid(), parent, title, null);
                        items.Add(folder);
                        pendingFolder = folder.Id;
                    }
                    else if (name == "a")
                    {
                        var url = node.Attributes?.FirstOrDefault(a => a.Name.Equals("href", StringComparison.OrdinalIgnoreCase))?.Value;
                        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                        {
                            var title = TextOf(node).Trim();
                            items.Add(new BookmarkItem(Guid.NewGuid(), parent, title.Length == 0 ? uri.ToString() : title, uri.ToString()));
                        }
                        pendingFolder = null;
                    }
                    else if (name == "dl")
                    {
                        var childPending = (Guid?)null;
                        Walk(node.Children ?? [], pendingFolder ?? parent, ref childPending, depth + 1);
                        pendingFolder = null;
                    }
                    else if (node.Children is { Count: > 0 }) Walk(node.Children, parent, ref pendingFolder, depth + 1);
                }
            }
        }
    }

    private static ImportedHtmlNode? FindList(IReadOnlyList<ImportedHtmlNode> nodes)
    {
        var pending = new Stack<ImportedHtmlNode>(nodes.Reverse());
        while (pending.TryPop(out var node))
        {
            if (node.Name?.Equals("dl", StringComparison.OrdinalIgnoreCase) == true) return node;
            if (node.Children is { Count: > 0 })
                foreach (var child in node.Children.Reverse()) pending.Push(child);
        }
        return null;
    }

    private static string TextOf(ImportedHtmlNode node)
    {
        var text = new StringBuilder();
        var pending = new Stack<ImportedHtmlNode>();
        pending.Push(node);
        while (pending.TryPop(out var item))
        {
            if (item.Kind == ImportedHtmlKind.Text) text.Append(item.Text);
            else if (item.Children is { Count: > 0 })
                foreach (var child in item.Children.Reverse()) pending.Push(child);
        }
        return text.ToString();
    }
}

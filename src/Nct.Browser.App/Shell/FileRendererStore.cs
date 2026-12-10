using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App.Shell;

internal sealed record FileRendererEntry(Guid Id, string Category, string Role, string Name, string Command, bool DefaultViewer);
internal sealed record FileRendererFile(int Version, List<FileRendererEntry> Entries);

/// <summary>The file viewer registry: which binaries or scripts handle a
/// category, as a renderer, viewer, or editor. Records only — nothing
/// here executes a renderer yet.</summary>
internal sealed class FileRendererStore(ProfileStore profile)
{
    public static readonly IReadOnlyList<string> Categories =
        ["spreadsheet", "text", "document", "archive", "image", "other"];
    public static readonly IReadOnlyList<string> Roles = ["Renderer", "Viewer", "Editor"];

    private readonly object gate = new();

    public IReadOnlyList<FileRendererEntry> Read()
    {
        lock (gate) return Load().OrderBy(entry => entry.Category).ThenBy(entry => entry.Role).ThenBy(entry => entry.Name).ToArray();
    }

    public FileRendererEntry Add(string category, string role, string name, string command)
    {
        if (!Categories.Contains(category, StringComparer.Ordinal)) throw new ArgumentException("Unknown file category.", nameof(category));
        if (!Roles.Contains(role, StringComparer.Ordinal)) throw new ArgumentException("Unknown registry role.", nameof(role));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Registry entries need a name.", nameof(name));
        if (string.IsNullOrWhiteSpace(command)) throw new ArgumentException("Registry entries need a binary or script.", nameof(command));
        lock (gate)
        {
            var entries = Load();
            var entry = new FileRendererEntry(Guid.NewGuid(), category, role, name.Trim(), command.Trim(), false);
            entries.Add(entry);
            Save(entries);
            return entry;
        }
    }

    public void Remove(Guid id)
    {
        lock (gate)
        {
            var entries = Load();
            if (entries.RemoveAll(entry => entry.Id == id) == 0) return;
            Save(entries);
        }
    }

    public void SetDefaultViewer(string category, Guid id)
    {
        if (!Categories.Contains(category, StringComparer.Ordinal)) throw new ArgumentException("Unknown file category.", nameof(category));
        lock (gate)
        {
            var entries = Load();
            var target = entries.FirstOrDefault(entry => entry.Id == id);
            if (target is null) throw new ArgumentException("Registry entry no longer exists.", nameof(id));
            if (target.Category != category || target.Role != "Viewer") throw new ArgumentException("Only a viewer of that category can be the default.", nameof(id));
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Category == category && entries[i].Role == "Viewer")
                    entries[i] = entries[i] with { DefaultViewer = entries[i].Id == id };
            Save(entries);
        }
    }

    private List<FileRendererEntry> Load()
    {
        var path = Path.Combine(profile.Root, "file-renderers.json");
        if (!File.Exists(path)) return [];
        try
        {
            var file = JsonSerializer.Deserialize<FileRendererFile>(File.ReadAllText(path));
            if (file is null || file.Version != 1 || file.Entries is null) throw new InvalidDataException("Unrecognized file renderer registry.");
            foreach (var entry in file.Entries)
                if (entry is null || entry.Id == Guid.Empty || !Categories.Contains(entry.Category, StringComparer.Ordinal) ||
                    !Roles.Contains(entry.Role, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(entry.Name) ||
                    string.IsNullOrWhiteSpace(entry.Command)) throw new InvalidDataException("Invalid registry entry.");
            return file.Entries;
        }
        catch (JsonException ex) { throw new InvalidDataException("File renderer registry is unreadable; it was left unchanged.", ex); }
    }

    private void Save(List<FileRendererEntry> entries)
    {
        var path = Path.Combine(profile.Root, "file-renderers.json");
        Directory.CreateDirectory(profile.Root);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new FileRendererFile(1, entries)));
            File.Move(temp, path, true);
        }
        finally { try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { BrowserDebugLog.LogException("file-renderers", ex); } }
    }
}

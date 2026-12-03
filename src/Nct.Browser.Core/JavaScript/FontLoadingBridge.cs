namespace Nct.Browser.Core.JavaScript;

/// <summary>One face in a page context's font set, surfaced opaquely
/// to script: the host (Rendering) owns the entries, the bindings
/// only read attributes and ask for transitions. Handles are stable
/// references — the same entry object for its whole context life —
/// so script wrappers keyed on them keep identity.</summary>
public interface IFontFaceHandle
{
    string Family { get; }
    string Source { get; }
    int WeightMin { get; }
    int WeightMax { get; }
    string Style { get; }
    /// <summary>One of "unloaded", "loading", "loaded", "error".</summary>
    string Status { get; }
}

/// <summary>The host side of the CSS Font Loading API, implemented
/// per page context in Rendering (which owns the set, the Skia
/// decoder and the FontResolver registration — none of which Core
/// may reference). The bindings hold this bridge plus the page's
/// network bridge: URL loads fetch through the checked script
/// transport and decode/register here.</summary>
public interface IFontLoadingBridge
{
    IReadOnlyList<IFontFaceHandle> Snapshot();
    bool Contains(IFontFaceHandle handle);
    /// <summary>Re-inserts a previously removed entry of this same
    /// set (the delete/add round-trip). Returns false when the
    /// handle is foreign or already present (the caller copies).</summary>
    bool Adopt(IFontFaceHandle handle);
    IFontFaceHandle Add(string family, string source, int weightMin, int weightMax, string style);
    bool Remove(IFontFaceHandle handle);
    void Clear();
    void MarkLoading(IFontFaceHandle handle);

    /// <summary>Decodes bytes and registers the face as a web font
    /// under the context owner. Returns null on success, else the
    /// failure message (recorded as the entry's error).</summary>
    string? RegisterBytes(IFontFaceHandle handle, byte[] bytes);

    void MarkError(IFontFaceHandle handle, string error);
    bool HasPending();
}

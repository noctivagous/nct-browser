using Nct.Browser.Core.JavaScript;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>The load status of one font face, mirroring the CSS Font
/// Loading API's FontFace.status values.</summary>
public enum PageFontStatus
{
    Unloaded,
    Loading,
    Loaded,
    Error,
}

/// <summary>One face in a context's font set: either parsed from a
/// document @font-face rule or constructed by script (new FontFace).
/// The registries never outlive their owner: the set dies with its
/// PageContext, and the typeface slot below is only a view — the
/// FontResolver web-font registration owns the SKTypeface lifetime
/// (UnregisterWebFonts disposes it at context teardown), so entries
/// must never dispose it.</summary>
public sealed class PageFontFace : IFontFaceHandle
{
    public PageFontFace(string family, string source, int weightMin, int weightMax, string style)
    {
        Family = family;
        Source = source;
        WeightMin = weightMin;
        WeightMax = weightMax;
        Style = style;
    }

    /// <summary>The family name, unquoted.</summary>
    public string Family { get; }

    /// <summary>The original source descriptor: the CSS url(...) form
    /// for @font-face and URL-constructed faces, "" for byte-backed
    /// (ArrayBuffer) faces. Display only — matching uses Family.</summary>
    public string Source { get; }

    public int WeightMin { get; }
    public int WeightMax { get; }
    public string Style { get; }

    /// <summary>The @font-face unicode-range descriptor, verbatim
    /// (null for script-constructed faces and rules that omit it;
    /// both mean the full range). Carried so the resolver can
    /// select among a family's subset faces by the text being
    /// shaped (section 276).</summary>
    public string? UnicodeRange { get; internal set; }

    public PageFontStatus Status { get; internal set; } = PageFontStatus.Unloaded;

    /// <summary>The decoded face once loaded. Owned by the
    /// FontResolver registration, never by this entry.</summary>
    public SKTypeface? Typeface { get; internal set; }

    /// <summary>The last load failure, if Status is Error.</summary>
    public string? Error { get; internal set; }

    public string StatusName => Status switch
    {
        PageFontStatus.Unloaded => "unloaded",
        PageFontStatus.Loading => "loading",
        PageFontStatus.Loaded => "loaded",
        _ => "error",
    };

    string IFontFaceHandle.Status => StatusName;

    /// <summary>The stylesheet base the rule was declared under
    /// (section 199): part of the entry's identity -- the same
    /// family and relative source under two different bases are
    /// two faces. Null for script-constructed faces.</summary>
    public Uri? BaseUri { get; internal set; }

    /// <summary>The rule identity the background fetch deduplicates
    /// on (the same key as PageContext.FontFacesFetched). The
    /// stylesheet base is part of the key (section 199).</summary>
    public static string RuleKey(string family, IEnumerable<string> sources, int weightMin, int weightMax, string style, Uri? baseUri = null) =>
        family + "|" + string.Join(",", sources) + "|" + weightMin + "-" + weightMax + "|" + style + "|" + (baseUri?.AbsoluteUri ?? "");
}

/// <summary>The context's font faces in insertion order: one entry
/// per @font-face rule (seeded when the view collects the
/// document's rules, settled when the background fetch lands) plus
/// script-constructed faces added through document.fonts. All
/// members are lock-guarded: the background fetch settles entries
/// off the engine thread while script reads them on it.</summary>
public sealed class FontFaceSet
{
    private readonly object gate = new();
    private readonly List<PageFontFace> faces = [];

    public int Size { get { lock (gate) return faces.Count; } }

    public PageFontFace Add(string family, string source, int weightMin, int weightMax, string style)
    {
        lock (gate)
        {
            var face = new PageFontFace(family, source, weightMin, weightMax, style);
            faces.Add(face);
            return face;
        }
    }

    public bool Contains(PageFontFace face)
    {
        lock (gate) return faces.Contains(face);
    }

    /// <summary>Re-inserts a previously removed entry of this set
    /// (delete/add round-trip), preserving its identity and status.
    /// Entries from another context are never adopted here.</summary>
    internal bool Insert(PageFontFace face)
    {
        lock (gate)
        {
            if (faces.Contains(face)) return false;
            faces.Add(face);
            return true;
        }
    }

    public bool Remove(PageFontFace face)
    {
        lock (gate) return faces.Remove(face);
    }

    public void Clear()
    {
        lock (gate) faces.Clear();
    }

    public void ForEach(Action<PageFontFace> action)
    {
        PageFontFace[] snapshot;
        lock (gate) snapshot = faces.ToArray();
        foreach (var face in snapshot) action(face);
    }

    public IReadOnlyList<PageFontFace> Snapshot()
    {
        lock (gate) return faces.ToArray();
    }

    /// <summary>Returns the existing entry for an @font-face rule or
    /// seeds it (status Loading — the fetch is imminent). Idempotent
    /// across the pre-publish and post-script collections.</summary>
    public PageFontFace GetOrAddRule(CssFontFaceRule rule)
    {
        var first = rule.Sources.Count > 0 ? rule.Sources[0].Url : "";
        lock (gate)
        {
            foreach (var face in faces)
            {
                if (face.Source == first
                    && face.BaseUri == rule.BaseUri
                    && string.Equals(face.Family, rule.Family, StringComparison.OrdinalIgnoreCase)
                    && face.WeightMin == rule.WeightMin && face.WeightMax == rule.WeightMax
                    && string.Equals(face.Style, rule.Style, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(face.UnicodeRange, rule.UnicodeRange, StringComparison.OrdinalIgnoreCase))
                    return face;
            }
            // @font-face entries carry the first source as their
            // display descriptor; multi-source fallback stays with
            // the fetch (the entry settles on the winning source).
            var seeded = new PageFontFace(rule.Family, first, rule.WeightMin, rule.WeightMax, rule.Style)
            {
                Status = PageFontStatus.Loading,
                BaseUri = rule.BaseUri,
                UnicodeRange = rule.UnicodeRange,
            };
            faces.Add(seeded);
            return seeded;
        }
    }

    internal void MarkLoading(PageFontFace face)
    {
        lock (gate)
        {
            if (!faces.Contains(face)) return;
            face.Status = PageFontStatus.Loading;
            face.Error = null;
        }
    }

    /// <summary>Settles an entry back to unloaded (section 197):
    /// a rule whose conditional context does not admit it on this
    /// page is never fetched, so the loading state seeding gave
    /// it in anticipation of the fetch pass must not persist (it
    /// would hold document.fonts.ready open forever).</summary>
    internal void MarkUnloaded(PageFontFace face)
    {
        lock (gate)
        {
            if (!faces.Contains(face)) return;
            face.Status = PageFontStatus.Unloaded;
            face.Typeface = null;
            face.Error = null;
        }
    }

    internal void MarkLoaded(PageFontFace face, SKTypeface typeface)
    {
        lock (gate)
        {
            if (!faces.Contains(face)) return;
            face.Status = PageFontStatus.Loaded;
            face.Typeface = typeface;
            face.Error = null;
        }
    }

    internal void MarkError(PageFontFace face, string error)
    {
        lock (gate)
        {
            if (!faces.Contains(face)) return;
            face.Status = PageFontStatus.Error;
            face.Typeface = null;
            face.Error = error;
        }
    }

    /// <summary>Marks every still-loading entry as failed (pages with
    /// no base URI never fetch: LoadBytesAsync contexts).</summary>
    internal void MarkAllLoadingAsError(string error)
    {
        lock (gate)
        {
            foreach (var face in faces)
            {
                if (face.Status != PageFontStatus.Loading) continue;
                face.Status = PageFontStatus.Error;
                face.Typeface = null;
                face.Error = error;
            }
        }
    }

    /// <summary>True while any entry is still loading (drives
    /// document.fonts.ready settlement).</summary>
    public bool HasPending()
    {
        lock (gate) return faces.Any(f => f.Status == PageFontStatus.Loading);
    }
}

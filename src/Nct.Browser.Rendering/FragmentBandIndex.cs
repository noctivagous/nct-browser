using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The spatial fragment index prototype (scrolling programme,
/// Report 5, WS2): an immutable vertical band index over one
/// committed layout generation. The painter's cull traversal is
/// O(document) per paint — Report 4 measured 156,006 fragments
/// visited to draw 331 on long-text — so the index answers the
/// question the cull actually asks ("which fragments can paint
/// into this vertical band?") without walking the document.
///
/// Design points, per the workstream ruling:
/// - Bounds are the painter's own cull bounds, replicated exactly:
///   the border box, mapped through the fragment's composed
///   transform when it has one, grown for text glyph overhang.
///   A fragment carrying a box-shadow is never culled by the
///   painter, so it is not banded at all — it lives in the
///   always-candidate set.
/// - Candidates come back in ORIGINAL paint order (ascending
///   fragment index), so stacking and clipping behaviour are
///   unchanged; the painter's own cull test still runs per
///   candidate, which makes the index a conservative pre-filter:
///   it can only ever over-include, never omit.
/// - A fragment whose bounds span more than MaxBands bands goes
///   to the always set instead of being duplicated everywhere —
///   that bounds worst-case memory at MaxBands entries per
///   fragment (the spanning-duplication measurement).
/// - Construction is one pass: O(N) time, O(entries) memory, no
///   per-fragment allocation beyond the band lists. It is built
///   alongside the committed layout capture, only when the
///   fragment count makes traversal worth avoiding, and its
///   lifetime follows the layout generation that produced it.
/// - The interface is two-dimensional-ready: bands are keyed by
///   the vertical interval today; Query takes a full rect and a
///   future horizontal banding slots into the same shape.
/// </summary>
public sealed class FragmentBandIndex
{
    /// <summary>Vertical band height in document pixels.</summary>
    public const double BandHeight = 256;

    /// <summary>Fragments spanning more bands than this are
    /// always-candidates instead of being duplicated per band.</summary>
    public const int MaxBands = 64;

    private readonly List<int>[] bands;
    private readonly int[] always;
    private readonly double minY;

    private FragmentBandIndex(List<int>[] bands, int[] always, double minY, int fragmentCount, long indexedEntries, long buildMilliseconds)
    {
        this.bands = bands;
        this.always = always;
        this.minY = minY;
        FragmentCount = fragmentCount;
        IndexedEntries = indexedEntries;
        BuildMilliseconds = buildMilliseconds;
    }

    /// <summary>Fragments in the indexed layout.</summary>
    public int FragmentCount { get; }

    /// <summary>Total band entries, including duplicates of
    /// spanning fragments — the memory measure.</summary>
    public long IndexedEntries { get; }

    /// <summary>Always-candidate fragments (shadow-carrying or
    /// spanning more than MaxBands bands).</summary>
    public int AlwaysCount => always.Length;

    /// <summary>Measured construction time.</summary>
    public long BuildMilliseconds { get; }

    public int BandCount => bands.Length;

    /// <summary>Builds the index for one layout generation. The
    /// bounds derivation mirrors FragmentPainter.Paint's cull test
    /// statement for statement; the pixel-equality Checks section is
    /// the guard that the two never drift apart.</summary>
    public static FragmentBandIndex Build(LayoutResult layout, IReadOnlyDictionary<string, ComputedStyle> styles, IReadOnlyDictionary<string, SKMatrix>? transforms, IReadOnlySet<string>? shadowNodes)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var fragments = layout.Fragments;
        // First pass: bounds per fragment (null = never painted:
        // zero-size, exactly as the painter skips it before culling).
        var bounds = new SKRect?[fragments.Count];
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        for (int i = 0; i < fragments.Count; i++)
        {
            var fragment = fragments[i];
            var rect = fragment.BorderBox;
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));
            bool neverCull = shadowNodes is not null
                ? fragment.SourceNodeId is { } shadowId && shadowNodes.Contains(shadowId)
                : FragmentPainter.FragmentHasBoxShadow(fragment, styles);
            if (neverCull) { bounds[i] = SKRect.Empty; continue; } // marker: always set (empty rect sentinel, checked by span)
            var test = transforms is not null && fragment.SourceNodeId is { } tid && transforms.TryGetValue(tid, out var matrix)
                ? matrix.MapRect(skRect)
                : skRect;
            if (fragment.Text is not null)
            {
                var grow = (float)Math.Max(2, (fragment.FontSize > 0 ? fragment.FontSize : 16) * 0.3);
                test = new SKRect(test.Left - grow, test.Top - 1, test.Right + grow, test.Bottom + 1);
            }
            bounds[i] = test;
            if (test.Top < lo) lo = test.Top;
            if (test.Bottom > hi) hi = test.Bottom;
        }
        if (double.IsInfinity(lo)) { lo = 0; hi = 0; }
        int bandCount = Math.Max(1, (int)Math.Ceiling((hi - lo) / BandHeight));
        var bandLists = new List<int>[bandCount];
        var alwaysList = new List<int>();
        long entries = 0;
        for (int i = 0; i < fragments.Count; i++)
        {
            if (bounds[i] is not { } b) continue;
            if (b == SKRect.Empty) { alwaysList.Add(i); continue; }
            int first = Math.Clamp((int)Math.Floor((b.Top - lo) / BandHeight), 0, bandCount - 1);
            int last = Math.Clamp((int)Math.Floor((Math.Max(b.Bottom, b.Top + 0.01) - lo) / BandHeight), 0, bandCount - 1);
            if (last - first + 1 > MaxBands) { alwaysList.Add(i); continue; }
            for (int band = first; band <= last; band++)
            {
                (bandLists[band] ??= []).Add(i);
                entries++;
            }
        }
        watch.Stop();
        return new FragmentBandIndex(bandLists, [.. alwaysList], lo, fragments.Count, entries + alwaysList.Count, watch.ElapsedMilliseconds);
    }

    /// <summary>Candidate fragment indices for a paint of the given
    /// cull rect, in ascending (paint) order. Over-inclusive by
    /// construction: every fragment the painter's cull would keep
    /// is present; the painter re-tests each candidate.</summary>
    public List<int> Candidates(SKRect cull)
    {
        var result = new List<int>(always);
        int first = Math.Clamp((int)Math.Floor((cull.Top - minY) / BandHeight), 0, bands.Length - 1);
        int last = Math.Clamp((int)Math.Floor((Math.Max(cull.Bottom, cull.Top + 0.01) - minY) / BandHeight), 0, bands.Length - 1);
        for (int band = first; band <= last; band++)
            if (bands[band] is { } list) result.AddRange(list);
        result.Sort();
        // The always set was prepended unsorted relative to the band
        // entries; a full sort restores paint order, and duplicates
        // cannot occur (a fragment is in exactly one of the two sets
        // per band range, but a spanning fragment appears in several
        // bands — dedupe consecutive duplicates after the sort).
        int write = 0;
        for (int read = 0; read < result.Count; read++)
        {
            if (write > 0 && result[write - 1] == result[read]) continue;
            result[write++] = result[read];
        }
        result.RemoveRange(write, result.Count - write);
        return result;
    }
}

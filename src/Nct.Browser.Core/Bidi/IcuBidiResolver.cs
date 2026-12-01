using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.Bidi;

/// <summary>
/// Bidirectional level resolution backed by ICU's ubidi — the maintained
/// reference implementation of UAX #9 that ships in Windows' system
/// icuuc.dll (present since Windows 10 1903; no binary to deploy). The
/// engine consumes only the levels (see IBidiResolver); visual ordering
/// is the engine's L2 permutation, cross-checked against ICU's
/// ubidi_reorderVisual in the checks.
/// </summary>
public sealed class IcuBidiResolver : IBidiResolver
{
    public static bool IsAvailable { get; } = Probe();

    private static bool Probe()
    {
        try
        {
            return NativeLibrary.TryLoad("icuuc", typeof(IcuBidiResolver).Assembly, null, out var handle)
                && handle != IntPtr.Zero
                && NativeLibrary.TryGetExport(handle, "ubidi_open", out _)
                && NativeLibrary.TryGetExport(handle, "ubidi_setPara", out _);
        }
        catch { return false; }
    }

    public BidiResult Resolve(string text, BidiParagraphDirection paragraphDirection)
    {
        if (!IsAvailable) throw new NotSupportedException("ICU (icuuc.dll) is not available on this system.");
        ArgumentNullException.ThrowIfNull(text);
        bool rtlHint = paragraphDirection == BidiParagraphDirection.RightToLeft;
        if (text.Length == 0) return new(rtlHint, []);
        var (levels, paraLevel) = ResolveCore(text, paragraphDirection);
        return new(paraLevel % 2 == 1, levels);
    }

    /// <summary>ICU's own visual ordering for a level array
    /// (ubidi_reorderVisual): the logical index of each character in
    /// display order. Exposed so tests can verify the engine's L2
    /// ordering against the reference implementation rather than against
    /// the engine's own logic. (ubidi_getVisualRun exists in the inbox
    /// build but does not write its direction output — verified
    /// 2026-11-30 — so reorderVisual is the reliable reference.)</summary>
    public static int[] ReorderVisual(byte[] levels)
    {
        if (!IsAvailable) throw new NotSupportedException("ICU (icuuc.dll) is not available on this system.");
        ArgumentNullException.ThrowIfNull(levels);
        var map = new int[levels.Length];
        if (levels.Length > 0) ubidi_reorderVisual(levels, levels.Length, map);
        return map;
    }

    private static (byte[] Levels, byte ParaLevel) ResolveCore(string text, BidiParagraphDirection paragraphDirection)
    {
        var bidi = OpenParagraph(text, paragraphDirection);
        try
        {
            var levels = new byte[text.Length];
            int pos = 0;
            while (pos < text.Length)
            {
                ubidi_getLogicalRun(bidi, pos, out int limit, out byte level);
                if (limit <= pos) throw new InvalidOperationException("ubidi_getLogicalRun did not advance.");
                for (int i = pos; i < limit; i++) levels[i] = level;
                pos = limit;
            }
            return (levels, ubidi_getParaLevel(bidi));
        }
        finally { ubidi_close(bidi); }
    }

    private static IntPtr OpenParagraph(string text, BidiParagraphDirection paragraphDirection)
    {
        var bidi = ubidi_open();
        if (bidi == IntPtr.Zero) throw new InvalidOperationException("ubidi_open failed.");
        // UBIDI_DEFAULT_LTR (0xFE): the paragraph level comes from the
        // first strong character (UAX #9 P2/P3), defaulting to LTR.
        byte paraLevel = paragraphDirection switch
        {
            BidiParagraphDirection.LeftToRight => (byte)0,
            BidiParagraphDirection.RightToLeft => (byte)1,
            _ => (byte)0xFE,
        };
        int status = 0;
        ubidi_setPara(bidi, text, text.Length, paraLevel, IntPtr.Zero, ref status);
        if (status < 0)
        {
            ubidi_close(bidi);
            throw new InvalidOperationException($"ubidi_setPara failed (UErrorCode {status}).");
        }
        return bidi;
    }

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern IntPtr ubidi_open();

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern void ubidi_close(IntPtr bidi);

    [DllImport("icuuc", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern void ubidi_setPara(IntPtr bidi, string text, int length, byte paraLevel, IntPtr embeddingLevels, ref int errorCode);

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern void ubidi_getLogicalRun(IntPtr bidi, int logicalPosition, out int logicalLimit, out byte level);

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern void ubidi_reorderVisual(byte[] levels, int length, [Out] int[] indexMap);

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern byte ubidi_getParaLevel(IntPtr bidi);
}

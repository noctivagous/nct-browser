using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>Variable-webfont instancing (§380): Google Fonts now
/// serves Inter and Roboto as VARIABLE subsets (wght 100..900,
/// default 400) even when the css2 request names a single weight.
/// This Skia build has no variation-instantiation API (no managed
/// binding, and sk_typeface_make_clone is not exported), so a
/// variable face used as-is always renders its DEFAULT instance:
/// font-weight: 700 text came out regular on nasa.gov while Chrome
/// (which instances the face at the requested weight) is bold.
/// The general fix pins the requested weight through the
/// already-shipped hb-subset API: pinning the wght axis to a
/// single value fully instances it, and the pinned face is an
/// ordinary static typeface, so shaping and drawing both see the
/// requested design. Faces without a wght axis pass through
/// untouched, and any failure (native entry missing, corrupt
/// tables) falls back to the unpinned face.</summary>
internal static class VariableFont
{
    private static readonly object gate = new();
    private static readonly Dictionary<SKTypeface, (float Min, float Def, float Max)?> axesCache = new();
    private static readonly Dictionary<(SKTypeface Base, int Weight), SKTypeface?> pinCache = new();

    /// <summary>The pinned static instance of a webfont face at
    /// the requested CSS weight (clamped to the face's wght axis
    /// range), or the face itself when it is not a variable font
    /// or pinning fails. Results are cached per face and weight;
    /// <see cref="ClearCache"/> disposes the pinned instances.</summary>
    public static SKTypeface ForWeight(SKTypeface face, int weight)
    {
        if (!TryGetWghtAxis(face, out var min, out _, out var max)) return face;
        var w = Math.Clamp(weight, (int)MathF.Ceiling(min), (int)MathF.Floor(max));
        lock (gate)
        {
            if (pinCache.TryGetValue((face, w), out var cached)) return cached ?? face;
            var pinned = TryPin(face, (float)w);
            pinCache[(face, w)] = pinned;
            return pinned ?? face;
        }
    }

    /// <summary>Disposes every pinned instance and drops the
    /// caches. Called when webfont registrations are torn down;
    /// the pinned faces are rebuilt lazily on demand.</summary>
    public static void ClearCache()
    {
        lock (gate)
        {
            foreach (var pinned in pinCache.Values)
                try { pinned?.Dispose(); } catch { }
            pinCache.Clear();
            axesCache.Clear();
        }
    }

    private static bool TryGetWghtAxis(SKTypeface face, out float min, out float def, out float max)
    {
        min = def = max = 0;
        lock (gate)
        {
            if (axesCache.TryGetValue(face, out var cached))
            {
                if (cached is not { } axis) return false;
                (min, def, max) = axis;
                return true;
            }
            var parsed = ParseWghtAxis(face);
            axesCache[face] = parsed;
            if (parsed is not { } found) return false;
            (min, def, max) = found;
            return true;
        }
    }

    /// <summary>Reads the wght axis limits from the face's own
    /// sfnt (fvar table), or null when the face is not a variable
    /// font or its tables do not parse.</summary>
    private static (float Min, float Def, float Max)? ParseWghtAxis(SKTypeface face)
    {
        try
        {
            using var stream = face.OpenStream();
            using var data = SKData.Create(stream);
            var bytes = data.ToArray();
            if (bytes.Length < 12) return null;
            int numTables = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(4, 2));
            int fvarOffset = -1;
            for (var i = 0; i < numTables; i++)
            {
                int entry = 12 + 16 * i;
                if (entry + 16 > bytes.Length) return null;
                if (bytes[entry] == (byte)'f' && bytes[entry + 1] == (byte)'v'
                    && bytes[entry + 2] == (byte)'a' && bytes[entry + 3] == (byte)'r')
                {
                    fvarOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(entry + 8, 4));
                    break;
                }
            }
            if (fvarOffset < 0 || fvarOffset + 16 > bytes.Length) return null;
            int axesOffset = fvarOffset + BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(fvarOffset + 4, 2));
            int axisCount = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(fvarOffset + 8, 2));
            int axisSize = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(fvarOffset + 10, 2));
            if (axisSize < 20) return null;
            for (var i = 0; i < axisCount; i++)
            {
                int axis = axesOffset + i * axisSize;
                if (axis + 20 > bytes.Length) return null;
                if (bytes[axis] == (byte)'w' && bytes[axis + 1] == (byte)'g'
                    && bytes[axis + 2] == (byte)'h' && bytes[axis + 3] == (byte)'t')
                {
                    float min = Fixed(bytes, axis + 4), def = Fixed(bytes, axis + 8), max = Fixed(bytes, axis + 12);
                    if (min > def || def > max || min >= max) return null;
                    return (min, def, max);
                }
            }
            return null;
        }
        catch { return null; }

        static float Fixed(byte[] bytes, int offset) =>
            (float)BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset, 4)) / 65536f;
    }

    /// <summary>Fully instances the face's wght axis at the given
    /// value through hb-subset, returning the pinned static face,
    /// or null when pinning fails for any reason.</summary>
    private static SKTypeface? TryPin(SKTypeface face, float weight)
    {
        IntPtr input = IntPtr.Zero, source = IntPtr.Zero, sourceBlob = IntPtr.Zero;
        IntPtr output = IntPtr.Zero, outputBlob = IntPtr.Zero;
        try
        {
            using var stream = face.OpenStream();
            using var data = SKData.Create(stream);
            var bytes = data.ToArray();
            if (bytes.Length == 0) return null;
            // DUPLICATE (0): hb-subset copies the bytes, so the
            // unmanaged copy is freed right after blob creation.
            IntPtr unmanaged = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
                sourceBlob = HbSubset.hb_blob_create(unmanaged, (uint)bytes.Length, 0, IntPtr.Zero, IntPtr.Zero);
            }
            finally { Marshal.FreeHGlobal(unmanaged); }
            if (sourceBlob == IntPtr.Zero) return null;
            source = HbSubset.hb_face_create(sourceBlob, 0);
            if (source == IntPtr.Zero) return null;
            input = HbSubset.hb_subset_input_create_or_fail();
            if (input == IntPtr.Zero) return null;
            // Retain the source's full character coverage: the
            // subset input's unicode set starts empty (pinning
            // alone would drop every outline), so collect the
            // source face's unicodes into it before instancing.
            HbSubset.hb_face_collect_unicodes(source, HbSubset.hb_subset_input_unicode_set(input));
            const uint WghtTag = ((uint)'w' << 24) | ((uint)'g' << 16) | ((uint)'h' << 8) | (uint)'t';
            if (HbSubset.hb_subset_input_pin_axis_location(input, source, WghtTag, weight) == 0) return null;
            output = HbSubset.hb_subset_or_fail(source, input);
            if (output == IntPtr.Zero) return null;
            outputBlob = HbSubset.hb_face_reference_blob(output);
            if (outputBlob == IntPtr.Zero) return null;
            IntPtr p = HbSubset.hb_blob_get_data(outputBlob, out uint length);
            if (p == IntPtr.Zero || length == 0) return null;
            var pinned = new byte[length];
            Marshal.Copy(p, pinned, 0, (int)length);
            return SKTypeface.FromData(SKData.CreateCopy(pinned));
        }
        catch { return null; }
        finally
        {
            if (outputBlob != IntPtr.Zero) try { HbSubset.hb_blob_destroy(outputBlob); } catch { }
            if (output != IntPtr.Zero) try { HbSubset.hb_face_destroy(output); } catch { }
            if (input != IntPtr.Zero) try { HbSubset.hb_subset_input_destroy(input); } catch { }
            if (source != IntPtr.Zero) try { HbSubset.hb_face_destroy(source); } catch { }
            else if (sourceBlob != IntPtr.Zero) try { HbSubset.hb_blob_destroy(sourceBlob); } catch { }
        }
    }

    private static class HbSubset
    {
        private const string Library = "libHarfBuzzSharp";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_blob_create(IntPtr data, uint length, int mode, IntPtr userData, IntPtr destroy);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_face_create(IntPtr blob, uint index);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_face_destroy(IntPtr face);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_blob_destroy(IntPtr blob);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_subset_input_create_or_fail();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_subset_input_pin_axis_location(IntPtr input, IntPtr face, uint axisTag, float value);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_subset_or_fail(IntPtr source, IntPtr input);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_subset_input_unicode_set(IntPtr input);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_face_collect_unicodes(IntPtr face, IntPtr unicodeSet);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_subset_input_destroy(IntPtr input);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_face_reference_blob(IntPtr face);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_blob_get_data(IntPtr blob, out uint length);
    }
}

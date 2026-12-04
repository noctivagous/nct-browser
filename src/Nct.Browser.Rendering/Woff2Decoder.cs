using System.Buffers.Binary;
using System.IO.Compression;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>WOFF2 (W3C) to sfnt conversion. This Skia build's
/// SKTypeface.FromData decodes TrueType/OpenType and WOFF 1.0 but
/// returns null for WOFF2, which is what most webfont CDNs serve
/// first (Roboto and YouTube Sans on youtube.com failed exactly
/// this way in the phase-5 evidence: every @font-face fetch
/// downloaded in full, then "the font data did not decode").
/// Callers detect the 'wOF2' signature and route the bytes here;
/// the reconstructed sfnt goes to SKTypeface.FromData as usual.
///
/// Scope: single-font files (a 'ttcf' flavor is rejected - web
/// @font-face never serves collections). Table transforms
/// implemented: the glyf/loca reconstruction (transform version 0:
/// substream split, bbox bitmap, triplet-decoded points, simple
/// and composite glyphs, loca rebuilt from glyph offsets) and
/// the hmtx version-1 transform (LSB arrays elided and rebuilt
/// from glyph xMin values). Every other table must carry its
/// null transform and is copied verbatim; CFF-flavoured fonts
/// (flavor 'OTTO', no glyf table) work through that same verbatim
/// path. Any other transform version, an unknown transform, or
/// malformed data of any kind fails the whole conversion (null)
/// so the caller reports the honest "did not decode" error -
/// never a partially reconstructed font.</summary>
internal static class Woff2Decoder
{
    /// <summary>True when the bytes start with the WOFF2 signature.</summary>
    public static bool IsWoff2(byte[] data) =>
        data.Length >= 4 && data[0] == (byte)'w' && data[1] == (byte)'O' && data[2] == (byte)'F' && data[3] == (byte)'2';

    /// <summary>Converts WOFF2 bytes to an sfnt (TTF/OTF) byte
    /// array, or returns null when the data is not a decodable
    /// WOFF2 font within the implemented scope.</summary>
    public static byte[]? TryConvertToSfnt(byte[] woff2)
    {
        try { return Convert(woff2); }
        catch (Exception) { return null; }
    }

    private sealed class Fail : Exception { }

    private static byte[] Convert(byte[] data)
    {
        if (data.Length < 48 || !IsWoff2(data)) throw new Fail();
        var flavor = U32(data, 4);
        if (flavor == 0x74746366) throw new Fail(); // 'ttcf': collections unsupported
        var length = U32(data, 8);
        if (length > (uint)data.Length) throw new Fail();
        var numTables = U16(data, 12);
        if (numTables == 0) throw new Fail();
        var totalSfntSize = U32(data, 16);
        var totalCompressedSize = U32(data, 20);
        // Sanity bound (the reference decoder's plausible-ratio
        // guard): refuse absurd expansion claims up front.
        if (totalSfntSize == 0 || totalSfntSize > 512u * 1024 * 1024) throw new Fail();
        if (totalCompressedSize == 0) throw new Fail();

        // ---- Table directory ----
        var reader = new Reader(data, 48, data.Length - 48);
        var tables = new List<Table>();
        uint srcOffset = 0;
        for (var i = 0; i < numTables; i++)
        {
            var flagByte = reader.U8();
            var tagIndex = flagByte & 0x3F;
            var xformVersion = (flagByte >> 6) & 0x03;
            string tag;
            if (tagIndex == 0x3F)
            {
                var raw = reader.Bytes(4);
                tag = new string(new[] { (char)raw[0], (char)raw[1], (char)raw[2], (char)raw[3] });
            }
            else tag = KnownTags[tagIndex];
            var originalLength = reader.Base128();
            // Transform determination (spec 4.1 / reference):
            // glyf+loca are transformed iff version == 0; every
            // other table is transformed iff version != 0.
            var transformed = tag is "glyf" or "loca" ? xformVersion == 0 : xformVersion != 0;
            var transformLength = originalLength;
            if (transformed)
            {
                transformLength = reader.Base128();
                if (tag == "loca" && transformLength != 0) throw new Fail();
            }
            if (srcOffset + transformLength < srcOffset) throw new Fail();
            tables.Add(new Table
            {
                Tag = tag,
                XformVersion = xformVersion,
                Transformed = transformed,
                OriginalLength = originalLength,
                TransformLength = transformLength,
                SrcOffset = srcOffset,
            });
            srcOffset += transformLength;
        }
        // (srcOffset now totals the transform lengths, i.e. the
        // DECOMPRESSED size; totalCompressedSize is the size of
        // the Brotli stream in the file - the two differ.)

        // ---- The one Brotli stream over all transformed data ----
        var compressedStart = 48 + reader.Position;
        if (compressedStart + (long)totalCompressedSize > data.Length) throw new Fail();
        byte[] decompressed;
        using (var input = new MemoryStream(data, compressedStart, (int)totalCompressedSize, writable: false))
        using (var brotli = new BrotliStream(input, CompressionMode.Decompress))
        using (var output = new MemoryStream())
        {
            brotli.CopyTo(output);
            decompressed = output.ToArray();
        }
        if (decompressed.Length != (int)srcOffset) throw new Fail();

        // ---- Per-table reconstruction, in directory order ----
        var glyf = tables.FirstOrDefault(t => t.Tag == "glyf");
        var loca = tables.FirstOrDefault(t => t.Tag == "loca");
        if ((glyf is null) != (loca is null)) throw new Fail();
        if (glyf is not null && loca is not null && glyf.Transformed != loca.Transformed) throw new Fail();

        var info = new FontInfo();
        // hhea's numberOfHMetrics is needed by the hmtx transform;
        // hhea itself is always a verbatim table.
        var hhea = tables.FirstOrDefault(t => t.Tag == "hhea");
        if (hhea is not null)
        {
            if (hhea.Transformed || hhea.OriginalLength < 36) throw new Fail();
            info.NumHMetrics = U16(decompressed, (int)hhea.SrcOffset + 34);
        }

        // The hmtx transform rebuilds LSBs from the glyf
        // reconstruction's xMin values, so glyf/loca are always
        // reconstructed first, whatever the directory order.
        if (glyf is not null && glyf.Transformed)
        {
            var (glyfBytes, locaBytes, glyphInfo) = ReconstructGlyf(
                decompressed, (int)glyf.SrcOffset, (int)glyf.TransformLength, (int)loca!.OriginalLength);
            info.NumGlyphs = glyphInfo.NumGlyphs;
            info.IndexFormat = glyphInfo.IndexFormat;
            info.XMins = glyphInfo.XMins;
            glyf.Output = glyfBytes;
            loca.Output = locaBytes;
        }

        foreach (var table in tables)
        {
            var src = (int)table.SrcOffset;
            var srcLen = (int)table.TransformLength;
            if (table.Tag is "glyf" or "loca" && table.Transformed)
            {
                // Produced by the pre-pass above.
                if (table.Output is null) throw new Fail();
            }
            else if (!table.Transformed)
            {
                table.Output = decompressed.AsSpan(src, srcLen).ToArray();
            }
            else if (table.Tag == "hmtx")
            {
                if (table.XformVersion != 1) throw new Fail();
                table.Output = ReconstructHmtx(decompressed, src, srcLen, info);
            }
            else throw new Fail(); // unknown transform: fail clean, never guess
        }
        if (glyf is not null && loca!.Output is null)
        {
            // loca preceded glyf and glyf was untransformed: loca
            // is then a verbatim table too (handled above); a
            // transformed loca without output means the glyf path
            // never ran.
            if (loca.Transformed) throw new Fail();
        }
        foreach (var table in tables)
        {
            if (table.Output is null) throw new Fail();
            // No output-length equality check: reconstructed
            // tables legitimately differ from origLength (glyf
            // glyphs are 4-aligned on output, whatever the source
            // font's packing was). The reference decoder validates
            // only the loca length, which ReconstructGlyf does.
        }

        // ---- Assemble the sfnt ----
        return SfntAssembler.Assemble(flavor, tables.Select(t => (t.Tag, t.Output!)).ToList());
    }

    // ---- glyf / loca reconstruction (spec 5.1) ----

    private sealed class FontInfo
    {
        public int NumGlyphs;
        public int IndexFormat;
        public int NumHMetrics;
        public short[] XMins = Array.Empty<short>();
    }

    private static (byte[] Glyf, byte[] Loca, FontInfo Info) ReconstructGlyf(byte[] data, int dataOffset, int dataLength, int locaOriginalLength)
    {
        var header = new Reader(data, dataOffset, dataLength);
        _ = header.U16(); // version (encoders write 0; not validated, as in the reference)
        var flags = header.U16();
        var hasOverlapBitmap = (flags & 1) != 0;
        var numGlyphs = header.U16();
        var indexFormat = header.U16();
        var expectedLoca = (indexFormat != 0 ? 4 : 2) * (numGlyphs + 1);
        if (locaOriginalLength != expectedLoca) throw new Fail();
        var sizes = new int[7];
        for (var i = 0; i < 7; i++) sizes[i] = (int)header.U32();
        var offset = 36;
        var streams = new Reader[7];
        for (var i = 0; i < 7; i++)
        {
            if (sizes[i] < 0 || offset + sizes[i] > dataLength) throw new Fail();
            streams[i] = new Reader(data, dataOffset + offset, sizes[i]);
            offset += sizes[i];
        }
        byte[] overlapBitmap = Array.Empty<byte>();
        if (hasOverlapBitmap)
        {
            var bitmapLength = (numGlyphs + 7) >> 3;
            if (offset + bitmapLength > dataLength) throw new Fail();
            overlapBitmap = data.AsSpan(dataOffset + offset, bitmapLength).ToArray();
        }
        var nContourStream = streams[0];
        var nPointsStream = streams[1];
        var flagStream = streams[2];
        var glyphStream = streams[3];
        var compositeStream = streams[4];
        var bboxStream = streams[5];
        var instructionStream = streams[6];

        var bitmapLengthWords = ((numGlyphs + 31) >> 5) << 2;
        if (bboxStream.Remaining < bitmapLengthWords) throw new Fail();
        var bboxBitmap = bboxStream.Bytes(bitmapLengthWords);

        var info = new FontInfo { NumGlyphs = numGlyphs, IndexFormat = indexFormat, XMins = new short[numGlyphs] };
        var glyfOut = new MemoryStream();
        var locaValues = new uint[numGlyphs + 1];

        for (var i = 0; i < numGlyphs; i++)
        {
            var haveBbox = (bboxBitmap[i >> 3] & (0x80 >> (i & 7))) != 0;
            var nContoursRaw = nContourStream.U16();
            var glyph = new MemoryStream();
            if (nContoursRaw == 0xFFFF)
            {
                // Composite glyph: an explicit bbox is mandatory.
                if (!haveBbox) throw new Fail();
                var compositeStart = compositeStream.Position;
                var haveInstructions = false;
                var compFlags = 0x20; // MORE_COMPONENTS, to enter the loop
                while ((compFlags & 0x20) != 0)
                {
                    compFlags = compositeStream.U16();
                    haveInstructions |= (compFlags & 0x100) != 0;
                    var argSize = 2 + ((compFlags & 0x01) != 0 ? 4 : 2);
                    if ((compFlags & 0x08) != 0) argSize += 2;
                    else if ((compFlags & 0x40) != 0) argSize += 4;
                    else if ((compFlags & 0x80) != 0) argSize += 8;
                    compositeStream.Skip(argSize);
                }
                var compositeSize = compositeStream.Position - compositeStart;
                var instructionSize = haveInstructions ? glyphStream.Read255UShort() : 0;
                W16(glyph, 0xFFFF);
                glyph.Write(bboxStream.Bytes(8), 0, 8);
                compositeStream.Position = compositeStart;
                glyph.Write(compositeStream.Bytes(compositeSize), 0, compositeSize);
                if (haveInstructions)
                {
                    W16(glyph, (ushort)instructionSize);
                    glyph.Write(instructionStream.Bytes(instructionSize), 0, instructionSize);
                }
            }
            else if (nContoursRaw > 0)
            {
                var nContours = nContoursRaw;
                var counts = new int[nContours];
                var totalPoints = 0;
                for (var j = 0; j < nContours; j++)
                {
                    counts[j] = nPointsStream.Read255UShort();
                    totalPoints += counts[j];
                    if (totalPoints >= (1 << 27)) throw new Fail();
                }
                if (flagStream.Remaining < totalPoints) throw new Fail();
                var flagStart = flagStream.Position;
                var tripletStart = glyphStream.Position;
                var points = TripletDecode(flagStream.RawData, flagStream.RawBase + flagStart, glyphStream.RawData, glyphStream.RawBase + tripletStart, totalPoints, out var tripletBytes);
                flagStream.Skip(totalPoints);
                glyphStream.Skip(tripletBytes);
                var instructionSize = glyphStream.Read255UShort();
                // Header + endPts + instructionLength, then
                // instructions, then flag/coordinate data.
                var head = new MemoryStream();
                W16(head, (ushort)nContours);
                if (haveBbox) head.Write(bboxStream.Bytes(8), 0, 8);
                else
                {
                    short xMin = 0, yMin = 0, xMax = 0, yMax = 0;
                    if (totalPoints > 0)
                    {
                        xMin = xMax = (short)points[0].X;
                        yMin = yMax = (short)points[0].Y;
                        foreach (var p in points)
                        {
                            if (p.X < xMin) xMin = (short)p.X;
                            if (p.X > xMax) xMax = (short)p.X;
                            if (p.Y < yMin) yMin = (short)p.Y;
                            if (p.Y > yMax) yMax = (short)p.Y;
                        }
                    }
                    W16(head, (ushort)xMin); W16(head, (ushort)yMin); W16(head, (ushort)xMax); W16(head, (ushort)yMax);
                }
                var endPoint = -1;
                foreach (var count in counts)
                {
                    endPoint += count;
                    if (endPoint >= 65536) throw new Fail();
                    W16(head, (ushort)endPoint);
                }
                W16(head, (ushort)instructionSize);
                head.Write(instructionStream.Bytes(instructionSize), 0, instructionSize);
                var hasOverlapBit = hasOverlapBitmap && (overlapBitmap[i >> 3] & (0x80 >> (i & 7))) != 0;
                glyph.Write(head.ToArray(), 0, (int)head.Length);
                StorePoints(glyph, points, hasOverlapBit);
            }
            else
            {
                // Empty glyph: no record at all. A bbox bit set
                // for it is cleared, not honoured (the stream's
                // 8 bytes are consumed and dropped - the
                // mustClearEmptyBBox conformance case, and what
                // fontTools does; the older reference decoder
                // rejected the font instead).
                if (haveBbox) bboxStream.Bytes(8);
            }
            locaValues[i] = (uint)glyfOut.Length;
            var glyphBytes = glyph.ToArray();
            glyfOut.Write(glyphBytes, 0, glyphBytes.Length);
            while ((glyfOut.Length & 3) != 0) glyfOut.WriteByte(0);
            if (nContoursRaw != 0)
            {
                // xMin sits at offset 2 of the stored record
                // (simple and composite alike).
                info.XMins[i] = (short)((glyphBytes[2] << 8) | glyphBytes[3]);
            }
        }
        locaValues[numGlyphs] = (uint)glyfOut.Length;
        var locaOut = new MemoryStream();
        foreach (var value in locaValues)
        {
            if (indexFormat != 0) W32(locaOut, value);
            else
            {
                if ((value & 1) != 0) throw new Fail();
                W16(locaOut, (ushort)(value >> 1));
            }
        }
        return (glyfOut.ToArray(), locaOut.ToArray(), info);
    }

    /// <summary>Triplet decoding (spec 5.2), ported from the
    /// reference decoder's TripletDecode: the flag byte's top bit
    /// is the inverted on-curve bit; the low 7 bits select the
    /// delta packing, and coordinates accumulate.</summary>
    private static (int X, int Y, bool OnCurve)[] TripletDecode(
        byte[] flagsData, int flagOffset,
        byte[] data, int dataOffset,
        int nPoints, out int bytesConsumed)
    {
        var points = new (int X, int Y, bool OnCurve)[nPoints];
        var x = 0;
        var y = 0;
        var index = 0;
        for (var i = 0; i < nPoints; i++)
        {
            var flagByte = flagsData[flagOffset + i];
            var onCurve = (flagByte >> 7) == 0;
            var flag = flagByte & 0x7F;
            var nDataBytes = flag < 84 ? 1 : flag < 120 ? 2 : flag < 124 ? 3 : 4;
            if (dataOffset + index + nDataBytes > data.Length) throw new Fail();
            int B(int k) => data[dataOffset + index + k];
            int dx, dy;
            if (flag < 10)
            {
                dx = 0;
                dy = WithSign(flag, ((flag & 14) << 7) + B(0));
            }
            else if (flag < 20)
            {
                dx = WithSign(flag, (((flag - 10) & 14) << 7) + B(0));
                dy = 0;
            }
            else if (flag < 84)
            {
                var b0 = flag - 20;
                var b1 = B(0);
                dx = WithSign(flag, 1 + (b0 & 0x30) + (b1 >> 4));
                dy = WithSign(flag >> 1, 1 + ((b0 & 0x0C) << 2) + (b1 & 0x0F));
            }
            else if (flag < 120)
            {
                var b0 = flag - 84;
                dx = WithSign(flag, 1 + ((b0 / 12) << 8) + B(0));
                dy = WithSign(flag >> 1, 1 + (((b0 % 12) >> 2) << 8) + B(1));
            }
            else if (flag < 124)
            {
                var b2 = B(1);
                dx = WithSign(flag, (B(0) << 4) + (b2 >> 4));
                dy = WithSign(flag >> 1, ((b2 & 0x0F) << 8) + B(2));
            }
            else
            {
                dx = WithSign(flag, (B(0) << 8) + B(1));
                dy = WithSign(flag >> 1, (B(2) << 8) + B(3));
            }
            index += nDataBytes;
            x = checked(x + dx);
            y = checked(y + dy);
            points[i] = (x, y, onCurve);
        }
        bytesConsumed = index;
        return points;
    }

    private static int WithSign(int flag, int baseValue) => (flag & 1) != 0 ? baseValue : -baseValue;

    /// <summary>Writes a simple glyph's flag + coordinate section
    /// in standard TrueType encoding (run-length repeated flags,
    /// short/same coordinate packing), ported from the reference
    /// decoder's StorePoints.</summary>
    private static void StorePoints(MemoryStream glyph, (int X, int Y, bool OnCurve)[] points, bool hasOverlapBit)
    {
        var flagsOut = new List<byte>();
        var xBytes = new List<byte>();
        var yBytes = new List<byte>();
        var lastFlag = -1;
        var repeatCount = 0;
        var lastFlagIndex = -1;
        var lastX = 0;
        var lastY = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var point = points[i];
            var flag = point.OnCurve ? 1 : 0;
            if (hasOverlapBit && i == 0) flag |= 1 << 6;
            var dx = point.X - lastX;
            var dy = point.Y - lastY;
            if (dx == 0) flag |= 1 << 4;
            else if (dx > -256 && dx < 256) { flag |= (1 << 1) | (dx > 0 ? 1 << 4 : 0); xBytes.Add((byte)Math.Abs(dx)); }
            else { xBytes.Add((byte)(dx >> 8)); xBytes.Add((byte)dx); }
            if (dy == 0) flag |= 1 << 5;
            else if (dy > -256 && dy < 256) { flag |= (1 << 2) | (dy > 0 ? 1 << 5 : 0); yBytes.Add((byte)Math.Abs(dy)); }
            else { yBytes.Add((byte)(dy >> 8)); yBytes.Add((byte)dy); }
            if (flag == lastFlag && repeatCount != 255)
            {
                flagsOut[lastFlagIndex] |= 1 << 3;
                repeatCount++;
            }
            else
            {
                if (repeatCount != 0) flagsOut.Add((byte)repeatCount);
                flagsOut.Add((byte)flag);
                lastFlagIndex = flagsOut.Count - 1;
                repeatCount = 0;
            }
            lastX = point.X;
            lastY = point.Y;
            lastFlag = flag;
        }
        if (repeatCount != 0) flagsOut.Add((byte)repeatCount);
        foreach (var b in flagsOut) glyph.WriteByte(b);
        foreach (var b in xBytes) glyph.WriteByte(b);
        foreach (var b in yBytes) glyph.WriteByte(b);
    }

    // ---- hmtx reconstruction (spec 5.4, transform version 1) ----

    private static byte[] ReconstructHmtx(byte[] data, int dataOffset, int dataLength, FontInfo info)
    {
        if (info.NumGlyphs == 0) throw new Fail(); // xMin source is the glyf reconstruction
        if (info.NumHMetrics < 1 || info.NumHMetrics > info.NumGlyphs) throw new Fail();
        var reader = new Reader(data, dataOffset, dataLength);
        var flags = reader.U8();
        // Bits 2-7 are reserved. The reference decoder rejects
        // the font when any is set; fontTools ignores them, and
        // the WPT transform-hmtx-003/004 fonts set them (0xFF)
        // in otherwise fully determined data - bits 0-1 alone
        // define the reconstruction, so they are ignored here.
        var hasProportionalLsbs = (flags & 1) == 0;
        var hasMonospaceLsbs = (flags & 2) == 0;
        // Both arrays present (flags 0) is accepted: the data is
        // fully in the stream, so reconstruction is unambiguous
        // (fontTools accepts it; the reference decoder rejects
        // it as an encoder eccentricity - not worth failing a
        // font over).
        var advances = new ushort[info.NumHMetrics];
        for (var i = 0; i < advances.Length; i++) advances[i] = reader.U16();
        var lsbs = new short[info.NumGlyphs];
        for (var i = 0; i < info.NumGlyphs; i++)
        {
            var fromStream = i < info.NumHMetrics ? hasProportionalLsbs : hasMonospaceLsbs;
            lsbs[i] = fromStream ? (short)reader.U16() : info.XMins[i];
        }
        if (reader.Remaining != 0) throw new Fail();
        var output = new MemoryStream();
        for (var i = 0; i < info.NumGlyphs; i++)
        {
            if (i < info.NumHMetrics) W16(output, advances[i]);
            W16(output, (ushort)lsbs[i]);
        }
        return output.ToArray();
    }

    // ---- plumbing ----

    private sealed class Table
    {
        public required string Tag;
        public int XformVersion;
        public bool Transformed;
        public uint OriginalLength;
        public uint TransformLength;
        public uint SrcOffset;
        public byte[]? Output;
    }

    private static readonly string[] KnownTags =
    {
        "cmap", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post",
        "cvt ", "fpgm", "glyf", "loca", "prep", "CFF ", "VORG", "EBDT",
        "EBLC", "gasp", "hdmx", "kern", "LTSH", "PCLT", "VDMX", "vhea",
        "vmtx", "BASE", "GDEF", "GPOS", "GSUB", "EBSC", "JSTF", "MATH",
        "CBDT", "CBLC", "COLR", "CPAL", "SVG ", "sbix", "acnt", "avar",
        "bdat", "bloc", "bsln", "cvar", "fdsc", "feat", "fmtx", "fvar",
        "gvar", "hsty", "just", "lcar", "mort", "morx", "opbd", "prop",
        "trak", "Zapf", "Silf", "Glat", "Gloc", "Feat", "Sill",
    };

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var i = 0;
        for (; i + 4 <= data.Length; i += 4) sum += U32(data, i);
        if (i < data.Length)
        {
            uint last = 0;
            for (var j = 0; i + j < data.Length; j++) last |= (uint)data[i + j] << (24 - 8 * j);
            sum += last;
        }
        return sum;
    }

    private static ushort U16(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadUInt16BigEndian(d.Slice(o, 2));
    private static uint U32(ReadOnlySpan<byte> d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d.Slice(o, 4));
    private static void W16(byte[] d, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(o, 2), v);
    private static void W32(byte[] d, int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(o, 4), v);
    private static void W16(MemoryStream s, ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); s.Write(b); }
    private static void W32(MemoryStream s, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); s.Write(b); }

    /// <summary>A bounds-checked big-endian cursor; every overrun
    /// is a clean conversion failure.</summary>
    private sealed class Reader
    {
        private readonly byte[] _data;
        private readonly int _base;
        private readonly int _length;

        public Reader(byte[] data, int baseOffset, int length)
        {
            _data = data;
            _base = baseOffset;
            _length = length;
        }

        public byte[] RawData => _data;
        public int RawBase => _base;
        public int Position { get; set; }
        public int Remaining => _length - Position;

        public byte U8()
        {
            if (Remaining < 1) throw new Fail();
            return _data[_base + Position++];
        }

        public ushort U16()
        {
            if (Remaining < 2) throw new Fail();
            var v = BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(_base + Position, 2));
            Position += 2;
            return v;
        }

        public uint U32()
        {
            if (Remaining < 4) throw new Fail();
            var v = BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_base + Position, 4));
            Position += 4;
            return v;
        }

        public byte[] Bytes(int count)
        {
            if (count < 0 || Remaining < count) throw new Fail();
            var v = _data.AsSpan(_base + Position, count).ToArray();
            Position += count;
            return v;
        }

        public void Skip(int count)
        {
            if (count < 0 || Remaining < count) throw new Fail();
            Position += count;
        }

        /// <summary>UIntBase128 (spec 3): at most 5 bytes, no
        /// leading zero byte, no 32-bit overflow.</summary>
        public uint Base128()
        {
            ulong result = 0;
            for (var i = 0; i < 5; i++)
            {
                var b = U8();
                if (i == 0 && b == 0x80) throw new Fail();
                result = (result << 7) | (ulong)(b & 0x7F);
                if ((b & 0x80) == 0)
                {
                    if (result > uint.MaxValue) throw new Fail();
                    return (uint)result;
                }
            }
            throw new Fail();
        }

        /// <summary>255UInt16 (spec 3): code 253 introduces a
        /// UInt16, 254 a byte + 506, 255 a byte + 253 (the order
        /// is deliberately counter-intuitive in the spec - the
        /// reference decoder and fontTools agree on it, and
        /// GenR102's instruction lengths prove it byte for byte).</summary>
        public int Read255UShort()
        {
            var code = U8();
            if (code < 253) return code;
            if (code == 253) return U16();
            if (code == 254) return U8() + 506;
            return U8() + 253;
        }
    }
}

/// <summary>Assembles a complete sfnt from reconstructed table
/// payloads: tables sorted by tag, correct searchRange /
/// entrySelector / rangeShift, per-table checksums (computed
/// with head's checkSumAdjustment reading zero), 4-byte table
/// alignment, and the final checkSumAdjustment
/// (0xB1B0AFBA minus the whole-font checksum) written into
/// head. Shared by the WOFF2 and WOFF1 converters.</summary>
internal static class SfntAssembler
{
    public static byte[] Assemble(uint flavor, List<(string Tag, byte[] Data)> tables)
    {
        var sorted = tables.OrderBy(t => t.Tag, StringComparer.Ordinal).ToList();
        var headerSize = 12 + 16 * sorted.Count;
        long total = headerSize;
        foreach (var table in sorted) total += (table.Data.Length + 3L) & ~3L;
        if (total > int.MaxValue) throw new InvalidDataException("sfnt too large");
        var sfnt = new byte[(int)total];
        W32(sfnt, 0, flavor);
        W16(sfnt, 4, (ushort)sorted.Count);
        var maxPow2 = 0;
        while ((1 << (maxPow2 + 1)) <= sorted.Count) maxPow2++;
        var searchRange = (ushort)((1 << maxPow2) << 4);
        W16(sfnt, 6, searchRange);
        W16(sfnt, 8, (ushort)maxPow2);
        W16(sfnt, 10, (ushort)((sorted.Count << 4) - searchRange));
        var offset = headerSize;
        var headOffset = -1;
        for (var i = 0; i < sorted.Count; i++)
        {
            var (tag, data) = sorted[i];
            if (tag == "head")
            {
                if (data.Length < 12) throw new InvalidDataException("head table too short");
                data = data.ToArray();
                data[8] = data[9] = data[10] = data[11] = 0;
                headOffset = offset;
            }
            var entry = 12 + 16 * i;
            for (var c = 0; c < 4; c++) sfnt[entry + c] = (byte)tag[c];
            W32(sfnt, entry + 4, Checksum(data));
            W32(sfnt, entry + 8, (uint)offset);
            W32(sfnt, entry + 12, (uint)data.Length);
            data.CopyTo(sfnt, offset);
            offset += (data.Length + 3) & ~3;
        }
        if (headOffset >= 0)
        {
            var adjustment = 0xB1B0AFBAu - Checksum(sfnt);
            W32(sfnt, headOffset + 8, adjustment);
        }
        return sfnt;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        var i = 0;
        for (; i + 4 <= data.Length; i += 4) sum += BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i, 4));
        if (i < data.Length)
        {
            uint last = 0;
            for (var j = 0; i + j < data.Length; j++) last |= (uint)data[i + j] << (24 - 8 * j);
            sum += last;
        }
        return sum;
    }

    private static void W16(byte[] d, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(o, 2), v);
    private static void W32(byte[] d, int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(o, 4), v);
}

/// <summary>WOFF 1.0 to sfnt conversion. Found while fixing
/// WOFF2: this Skia build does not decode WOFF1 either (five real
/// .woff files from the WebKit test tree all return null from
/// SKTypeface.FromData, despite the @font-face path's comment
/// claiming woff is handled), so WOFF1 sources failed with the
/// same "did not decode" error. The format is simple next to
/// WOFF2: a 44-byte header, a directory of 20-byte entries, and
/// per-table zlib compression (a table whose compressed length
/// equals its original length is stored verbatim). Malformed
/// data fails clean (null), like the WOFF2 converter.</summary>
internal static class Woff1Decoder
{
    public static bool IsWoff1(byte[] data) =>
        data.Length >= 4 && data[0] == (byte)'w' && data[1] == (byte)'O' && data[2] == (byte)'F' && data[3] == (byte)'F';

    public static byte[]? TryConvertToSfnt(byte[] woff)
    {
        try { return Convert(woff); }
        catch (Exception) { return null; }
    }

    private static byte[] Convert(byte[] data)
    {
        if (data.Length < 44 || !IsWoff1(data)) throw new InvalidDataException("not woff1");
        var flavor = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));
        var length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8, 4));
        if (length > (uint)data.Length) throw new InvalidDataException("woff1 length");
        var numTables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(12, 2));
        if (numTables == 0 || 44 + 20 * numTables > data.Length) throw new InvalidDataException("woff1 directory");
        var tables = new List<(string Tag, byte[] Data)>();
        for (var i = 0; i < numTables; i++)
        {
            var entry = 44 + 20 * i;
            var tag = new string(new[]
            {
                (char)data[entry], (char)data[entry + 1], (char)data[entry + 2], (char)data[entry + 3],
            });
            var offset = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 4, 4));
            var compLength = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 8, 4));
            var origLength = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 12, 4));
            if (compLength > origLength) throw new InvalidDataException("woff1 table lengths");
            if (offset + compLength > (uint)data.Length) throw new InvalidDataException("woff1 table range");
            byte[] tableData;
            if (compLength == origLength)
            {
                tableData = data.AsSpan((int)offset, (int)compLength).ToArray();
            }
            else
            {
                using var input = new MemoryStream(data, (int)offset, (int)compLength, writable: false);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                tableData = output.ToArray();
                if (tableData.Length != (int)origLength) throw new InvalidDataException("woff1 table size");
            }
            tables.Add((tag, tableData));
        }
        return SfntAssembler.Assemble(flavor, tables);
    }
}

/// <summary>The one decode entry point for webfont bytes at both
/// call sites (@font-face collection and the Font Loading API):
/// WOFF2 and WOFF1 bytes are converted to sfnt first (detected
/// by signature, so a mislabelled source still works), everything
/// else goes to Skia as-is. Returns null when the bytes do not
/// decode by any path - the callers' "the font data did not
/// decode" case.</summary>
internal static class WebFontDecode
{
    public static SKTypeface? TypefaceFromBytes(byte[] bytes)
    {
        var sfnt = Woff2Decoder.IsWoff2(bytes) ? Woff2Decoder.TryConvertToSfnt(bytes)
            : Woff1Decoder.IsWoff1(bytes) ? Woff1Decoder.TryConvertToSfnt(bytes)
            : null;
        if (sfnt is not null) return SKTypeface.FromData(SKData.CreateCopy(sfnt));
        if (Woff2Decoder.IsWoff2(bytes) || Woff1Decoder.IsWoff1(bytes)) return null;
        return SKTypeface.FromData(SKData.CreateCopy(bytes));
    }
}

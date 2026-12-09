// IndexedDB 3 (W3C) — key model, spec ordering, and the sort-blob codec.
//
// index.bs "Keys" (§ "compare two keys", pinned f9f83f1): a key has a
// type (number, date, string, binary, array) and a value (double,
// double ms, DOMString, byte sequence, list of keys). Type order is
// number < date < string < binary < array. Numbers/dates compare
// numerically, strings by UTF-16 code unit, binary unsigned bytewise,
// arrays element-recursive with a length tiebreak. -0 normalizes to
// +0 at key creation (the compare algorithm reports them equal, so
// one encoding must serve both).
//
// The sort blob is memcmp-ordered so SQLite can ORDER BY it directly:
// one tag byte (0x10/0x20/0x30/0x40/0x50, matching the type order),
// fixed 8-byte big-endian transformed doubles for number/date
// (negative inverts all bits, non-negative flips the sign bit — the
// standard float-to-memcmp transform), UTF-16BE bytes for strings,
// raw bytes for binary, and recursive element encodings for arrays.
// Variable-length payloads terminate with 0x00 0x00 and escape
// content 0x00 bytes as 0x00 0x01, so a terminator always sorts below
// any continuation (the prefix rule: a key ending here is less than
// a longer key sharing the prefix). The blob is order-only: exact
// keys travel separately as canonical tagged JSON (see
// ToCanonicalJson / ParseCanonicalJson), which is also the
// script<->host interchange form.
using System.Text;
using System.Text.Json;

namespace Nct.Browser.Core.IndexedDb;

public enum IdbKeyType : byte { Number, Date, String, Binary, Array }

public sealed class IdbKey
{
    public IdbKeyType Type { get; }
    public double NumberValue { get; }
    public double DateValue { get; }
    public string StringValue { get; }
    public byte[] BinaryValue { get; }
    public IReadOnlyList<IdbKey> ArrayValue { get; }

    private IdbKey(IdbKeyType type, double number, double date, string? str, byte[]? bin, IReadOnlyList<IdbKey>? arr)
    {
        Type = type;
        NumberValue = number;
        DateValue = date;
        StringValue = str ?? "";
        BinaryValue = bin ?? [];
        ArrayValue = arr ?? [];
    }

    public static IdbKey FromNumber(double value)
    {
        if (double.IsNaN(value)) throw new IdbKeyException("A number key must not be NaN.");
        return new IdbKey(IdbKeyType.Number, value == 0 ? 0.0 : value, 0, null, null, null);
    }

    public static IdbKey FromDate(double ms)
    {
        if (double.IsNaN(ms)) throw new IdbKeyException("A date key must have a finite time value.");
        return new IdbKey(IdbKeyType.Date, 0, ms, null, null, null);
    }

    public static IdbKey FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new IdbKey(IdbKeyType.String, 0, 0, value, null, null);
    }

    public static IdbKey FromBinary(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new IdbKey(IdbKeyType.Binary, 0, 0, null, (byte[])value.Clone(), null);
    }

    public static IdbKey FromArray(IReadOnlyList<IdbKey> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach (var item in items) ArgumentNullException.ThrowIfNull(item);
        return new IdbKey(IdbKeyType.Array, 0, 0, null, null, [.. items]);
    }

    private static int TypeRank(IdbKeyType type) => type switch
    {
        IdbKeyType.Number => 0,
        IdbKeyType.Date => 1,
        IdbKeyType.String => 2,
        IdbKeyType.Binary => 3,
        _ => 4,
    };

    /// <summary>index.bs "compare two keys": -1 / 0 / 1.</summary>
    public static int Compare(IdbKey? a, IdbKey? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return -1;
        if (b is null) return 1;
        if (a.Type != b.Type) return TypeRank(a.Type).CompareTo(TypeRank(b.Type));
        switch (a.Type)
        {
            case IdbKeyType.Number:
                if (a.NumberValue > b.NumberValue) return 1;
                if (a.NumberValue < b.NumberValue) return -1;
                return 0;
            case IdbKeyType.Date:
                if (a.DateValue > b.DateValue) return 1;
                if (a.DateValue < b.DateValue) return -1;
                return 0;
            case IdbKeyType.String:
                return CompareCodeUnits(a.StringValue, b.StringValue);
            case IdbKeyType.Binary:
                return CompareBytesUnsigned(a.BinaryValue, b.BinaryValue);
            default:
                {
                    int n = Math.Min(a.ArrayValue.Count, b.ArrayValue.Count);
                    for (int i = 0; i < n; i++)
                    {
                        int c = Compare(a.ArrayValue[i], b.ArrayValue[i]);
                        if (c != 0) return c;
                    }
                    return a.ArrayValue.Count.CompareTo(b.ArrayValue.Count);
                }
        }
    }

    private static int CompareCodeUnits(string a, string b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
        }
        return a.Length.CompareTo(b.Length);
    }

    private static int CompareBytesUnsigned(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
        }
        return a.Length.CompareTo(b.Length);
    }

    // ---- sort blob ----

    private const byte TagNumber = 0x10;
    private const byte TagDate = 0x20;
    private const byte TagString = 0x30;
    private const byte TagBinary = 0x40;
    private const byte TagArray = 0x50;

    /// <summary>Memcmp-ordered encoding (see file header). Equal keys
    /// (per Compare) encode to equal blobs; unequal keys order as
    /// Compare orders them.</summary>
    public static byte[] ToSortBlob(IdbKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var stream = new MemoryStream();
        AppendElement(stream, key);
        return stream.ToArray();
    }

    private static void AppendElement(MemoryStream stream, IdbKey key)
    {
        switch (key.Type)
        {
            case IdbKeyType.Number:
                stream.WriteByte(TagNumber);
                AppendDouble(stream, key.NumberValue);
                break;
            case IdbKeyType.Date:
                stream.WriteByte(TagDate);
                AppendDouble(stream, key.DateValue);
                break;
            case IdbKeyType.String:
                stream.WriteByte(TagString);
                AppendString(stream, key.StringValue);
                break;
            case IdbKeyType.Binary:
                stream.WriteByte(TagBinary);
                AppendEscaped(stream, key.BinaryValue);
                break;
            default:
                stream.WriteByte(TagArray);
                foreach (var item in key.ArrayValue) AppendElement(stream, item);
                stream.WriteByte(0x00);
                break;
        }
    }

    private static void AppendDouble(MemoryStream stream, double value)
    {
        ulong bits = (ulong)BitConverter.DoubleToInt64Bits(value);
        if ((bits & 0x8000_0000_0000_0000UL) != 0) bits = ~bits;
        else bits ^= 0x8000_0000_0000_0000UL;
        for (int shift = 56; shift >= 0; shift -= 8) stream.WriteByte((byte)(bits >> shift));
    }

    /// <summary>UTF-16 code units, raw: the framework encoders
    /// replace lone surrogates with U+FFFD, which would merge
    /// distinct keys. Units are written big-endian with content
    /// 0x00 bytes escaped as 0x00 0x01, then a 0x00 0x00
    /// terminator, so memcmp is code-unit order exactly.</summary>
    private static void AppendString(MemoryStream stream, string value)
    {
        foreach (char c in value)
        {
            byte hi = (byte)(c >> 8);
            byte lo = (byte)c;
            if (hi == 0x00) { stream.WriteByte(0x00); stream.WriteByte(0x01); }
            else stream.WriteByte(hi);
            if (lo == 0x00) { stream.WriteByte(0x00); stream.WriteByte(0x01); }
            else stream.WriteByte(lo);
        }
        stream.WriteByte(0x00);
        stream.WriteByte(0x00);
    }

    private static void AppendEscaped(MemoryStream stream, byte[] payload)
    {
        foreach (var b in payload)
        {
            if (b == 0x00) { stream.WriteByte(0x00); stream.WriteByte(0x01); }
            else stream.WriteByte(b);
        }
        stream.WriteByte(0x00);
        stream.WriteByte(0x00);
    }

    // ---- canonical tagged JSON (script<->host interchange + storage) ----

    /// <summary>{"t":"n"|"d"|"s"|"b"|"a","v":...}: numbers as JSON
    /// doubles, dates as ms doubles, strings raw, binary base64,
    /// arrays as lists. Round-trips exactly, including -0 (kept as
    /// a tagged value here; key creation still normalizes).</summary>
    public string ToCanonicalJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteCanonical(writer, this, preserveNegativeZero: true);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteCanonical(Utf8JsonWriter writer, IdbKey key, bool preserveNegativeZero)
    {
        writer.WriteStartObject();
        switch (key.Type)
        {
            case IdbKeyType.Number:
                WriteDouble(writer, "n", "ni", preserveNegativeZero ? key.NumberValue : (key.NumberValue == 0 ? 0.0 : key.NumberValue));
                break;
            case IdbKeyType.Date:
                WriteDouble(writer, "d", "di", key.DateValue);
                break;
            case IdbKeyType.String:
                writer.WriteString("t", "s");
                writer.WriteString("v", key.StringValue);
                break;
            case IdbKeyType.Binary:
                writer.WriteString("t", "b");
                writer.WriteString("v", Convert.ToBase64String(key.BinaryValue));
                break;
            default:
                writer.WriteString("t", "a");
                writer.WriteStartArray("v");
                foreach (var item in key.ArrayValue) WriteCanonical(writer, item, preserveNegativeZero: true);
                writer.WriteEndArray();
                break;
        }
        writer.WriteEndObject();
    }

    /// <summary>Finite doubles ride as JSON numbers; ±Infinity is
    /// not valid JSON, so it rides tagged ("ni"/"di" with s = ±1).
    /// NaN never appears: it is not a valid key.</summary>
    private static void WriteDouble(Utf8JsonWriter writer, string finiteTag, string infiniteTag, double value)
    {
        if (double.IsFinite(value))
        {
            writer.WriteString("t", finiteTag);
            writer.WriteNumber("v", value);
        }
        else
        {
            writer.WriteString("t", infiniteTag);
            writer.WriteNumber("s", value > 0 ? 1 : -1);
        }
    }

    public static IdbKey ParseCanonicalJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ParseElement(document.RootElement);
    }

    public static IdbKey ParseCanonicalJson(JsonElement element) => ParseElement(element);

    private static ulong DoubleToULong(double value) => (ulong)BitConverter.DoubleToInt64Bits(value);

    private static IdbKey ParseElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("t", out var tag))
            throw new IdbKeyException("A canonical key must be an object with a 't' tag.");
        var kind = tag.GetString();
        switch (kind)
        {
            case "n":
                {
                    double v = element.GetProperty("v").GetDouble();
                    if (double.IsNaN(v)) throw new IdbKeyException("A number key must not be NaN.");
                    return FromNumber(v);
                }
            case "ni":
                return FromNumber(element.GetProperty("s").GetInt32() > 0 ? double.PositiveInfinity : double.NegativeInfinity);
            case "d":
                {
                    double v = element.GetProperty("v").GetDouble();
                    if (double.IsNaN(v)) throw new IdbKeyException("A date key must have a finite time value.");
                    return FromDate(v);
                }
            case "di":
                return FromDate(element.GetProperty("s").GetInt32() > 0 ? double.PositiveInfinity : double.NegativeInfinity);
            case "s":
                return FromString(element.GetProperty("v").GetString() ?? throw new IdbKeyException("A string key must carry a string."));
            case "b":
                {
                    var text = element.GetProperty("v").GetString() ?? throw new IdbKeyException("A binary key must carry base64.");
                    try { return FromBinary(Convert.FromBase64String(text)); }
                    catch (FormatException ex) { throw new IdbKeyException("A binary key must carry valid base64.", ex); }
                }
            case "a":
                {
                    var items = new List<IdbKey>();
                    foreach (var item in element.GetProperty("v").EnumerateArray()) items.Add(ParseElement(item));
                    return FromArray(items);
                }
            default:
                throw new IdbKeyException($"Unknown canonical key tag '{kind}'.");
        }
    }

    public override string ToString() => ToCanonicalJson();
}

public sealed class IdbKeyException(string message, Exception? inner = null) : Exception(message, inner);

using System.Runtime.InteropServices;
using System.Text;
using Nct.Browser.Core.Debug;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.Lexbor;

/// <summary>
/// The real HTML parser: P/Invokes nctlexbor.dll (lexbor v2.7.0 amalgamation
/// plus the event-stream shim in Lexbor/native), which parses the bytes, walks
/// the native tree once into events, and destroys the native document before
/// returning — no native pointers escape, per IHtmlByteParser. When the DLL is
/// absent the parser reports unavailable and Parse throws NotSupportedException:
/// the browser never silently falls back to a different parser.
/// </summary>
public sealed class LexborHtmlParser : IStreamingHtmlParser
{
    private const string HtmlNamespace = "http://www.w3.org/1999/xhtml";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";

    static LexborHtmlParser() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static readonly Lazy<bool> available = new(() =>
        NativeLibrary.TryLoad("nctlexbor", typeof(LexborHtmlParser).Assembly, null, out _));
    public static bool IsAvailable => available.Value;

    private delegate int EventCallback(IntPtr ctx, int kind, IntPtr name, int ns, IntPtr text);
    private delegate int AttrCallback(IntPtr ctx, IntPtr name, IntPtr value);

    [DllImport("nctlexbor", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_parse_html(byte[] data, UIntPtr length, EventCallback onEvent, AttrCallback onAttr, IntPtr ctx);

    [DllImport("nctlexbor", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_parse_fragment(byte[] data, UIntPtr length, [MarshalAs(UnmanagedType.LPUTF8Str)] string contextTag, EventCallback onEvent, AttrCallback onAttr, IntPtr ctx);

    /// <summary>Parses an HTML fragment in the context of an element with the
    /// given tag name (the fragment algorithm behind insertAdjacentHTML). The
    /// result's roots are the fragment's top-level nodes, in order.</summary>
    public ParsedHtml ParseFragment(string html, string contextTag)
    {
        if (!IsAvailable)
            throw new NotSupportedException("The Lexbor native library (nctlexbor.dll) is not present in this build. Build it with src/Nct.Browser.Core/Lexbor/native/build-native.ps1.");
        var data = Encoding.UTF8.GetBytes(html);
        var builder = new Builder();
        EventCallback onEvent = builder.OnEvent;
        AttrCallback onAttr = builder.OnAttr;
        int rc = nct_parse_fragment(data, (UIntPtr)data.Length, contextTag, onEvent, onAttr, IntPtr.Zero);
        GC.KeepAlive(onEvent);
        GC.KeepAlive(onAttr);
        return rc switch
        {
            0 => builder.Build(),
            2 => throw new InvalidOperationException("Lexbor failed to parse the fragment."),
            4 => throw new InvalidOperationException("The fragment is nested too deeply for the import walk (limit 4096)."),
            _ => throw new InvalidOperationException($"Lexbor fragment import failed (native code {rc}).")
        };
    }

    /// <summary>Streaming production import: decode once, feed the
    /// native chunk session in boundary-preserving segments, and build
    /// the tree from the end-of-input snapshot. Script boundaries are
    /// recorded and drained; scripts execute in the post-import pass
    /// until Unit 3 adds per-boundary execution.</summary>
    public ParsedHtml ParseStreaming(ReadOnlyMemory<byte> bytes, string? encodingOverride)
    {
        var effective = Prepare(bytes, encodingOverride);
        using var session = new LexborStreamingParser.Session();
        foreach (var (offset, length) in LexborStreamingParser.SplitSegments(effective))
        {
            session.Feed(effective, offset, length);
            session.ClearRecorded();
        }
        session.Finish();
        return StreamingHtmlImport.ToParsedHtml(session.Snapshot(), session.CompatMode());
    }

    public ParsedHtml Parse(ReadOnlyMemory<byte> bytes, string? encodingOverride)
    {
        if (!IsAvailable)
            throw new NotSupportedException("The Lexbor native library (nctlexbor.dll) is not present in this build. Build it with src/Nct.Browser.Core/Lexbor/native/build-native.ps1.");
        var probeStart = ImportProbe.Enabled ? ImportProbe.Capture() : default;
        var effective = Prepare(bytes, encodingOverride);
        var prepared = ImportProbe.Enabled ? ImportProbe.Capture() : default;
        var builder = new Builder();
        EventCallback onEvent = builder.OnEvent;
        AttrCallback onAttr = builder.OnAttr;
        int rc = nct_parse_html(effective, (UIntPtr)effective.Length, onEvent, onAttr, IntPtr.Zero);
        if (ImportProbe.Enabled && builder.FirstEvent is { } first)
        {
            var end = ImportProbe.Capture();
            ImportProbe.Write("prepare", probeStart, prepared);
            ImportProbe.Write("native-parse-and-first-callback", prepared, first);
            ImportProbe.Write("native-walk-and-managed-parsed-tree", first, end);
        }
        GC.KeepAlive(onEvent);
        GC.KeepAlive(onAttr);
        return rc switch
        {
            0 => builder.Build(),
            2 => throw new InvalidOperationException("Lexbor failed to parse the document."),
            4 => throw new InvalidOperationException("The document is nested too deeply for the import walk (limit 4096)."),
            _ => throw new InvalidOperationException($"Lexbor import failed (native code {rc}).")
        };
    }

    /// <summary>Prepares bytes for lexbor. This build's lxb_html_document_parse does
    /// NOT skip a byte order mark — a BOM becomes a text node and forces the whole
    /// document into the body (verified against example.com) — so BOMs are handled
    /// here, where the IHtmlByteParser contract puts decoding. An explicit encoding
    /// (e.g. an HTTP charset) is honored by transcoding to UTF-8 without a BOM;
    /// lexbor then sniffs the document's own meta, which for pages that carry both
    /// agrees with the header. Unknown encoding names fall back to the raw bytes.</summary>
    internal static byte[] Prepare(ReadOnlyMemory<byte> bytes, string? encodingOverride)
    {
        var span = bytes.Span;
        if (string.IsNullOrWhiteSpace(encodingOverride))
        {
            if (span.StartsWith("\uFEFF"u8)) return span[3..].ToArray();
            if (span.Length >= 2 && span[0] == 0xFF && span[1] == 0xFE)
                return Encoding.UTF8.GetBytes(Encoding.Unicode.GetString(span[2..]));
            if (span.Length >= 2 && span[0] == 0xFE && span[1] == 0xFF)
                return Encoding.UTF8.GetBytes(Encoding.BigEndianUnicode.GetString(span[2..]));
            return bytes.ToArray();
        }
        var name = encodingOverride.Trim();
        if (name.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || name.Equals("utf8", StringComparison.OrdinalIgnoreCase))
            return span.StartsWith("\uFEFF"u8) ? span[3..].ToArray() : bytes.ToArray();
        try { return Encoding.UTF8.GetBytes(Encoding.GetEncoding(name).GetString(span)); }
        catch (ArgumentException) { return bytes.ToArray(); }
    }

    /// <summary>Builds the managed ParsedHtml tree from the shim's event stream.
    /// Attribute events always belong to the most recent element event.</summary>
    private sealed class Builder
    {
        public ImportProbe.Sample? FirstEvent;
        private sealed class Pending(ImportedHtmlKind kind, string? name, string? ns)
        {
            public ImportedHtmlKind Kind = kind;
            public string? Name = name;
            public string? Namespace = ns;
            public List<ImportedHtmlAttribute> Attributes = [];
            public List<ImportedHtmlNode> Children = [];
        }

        private readonly List<ImportedHtmlNode> roots = [];
        private readonly Stack<Pending> stack = new();
        private HtmlCompatMode compatMode = HtmlCompatMode.NoQuirks;
        private List<ImportedHtmlNode> Current => stack.Count > 0 ? stack.Peek().Children : roots;

        public int OnEvent(IntPtr ctx, int kind, IntPtr name, int ns, IntPtr text)
        {
            if (ImportProbe.Enabled && FirstEvent is null) FirstEvent = ImportProbe.Capture();
            try
            {
                switch (kind)
                {
                    case 1:
                    case 2:
                        var elementName = Str(name);
                        stack.Push(new(kind == 2 ? ImportedHtmlKind.Template : ImportedHtmlKind.Element,
                            ns == 1 ? elementName.ToLowerInvariant() : elementName, MapNamespace(ns)));
                        break;
                    case 3: Current.Add(new(ImportedHtmlKind.Text, Text: Str(text))); break;
                    case 4: Current.Add(new(ImportedHtmlKind.Comment, Text: Str(text))); break;
                    case 5: Current.Add(new(ImportedHtmlKind.Doctype)); break;
                    case 7:
                        // The document compatibility mode, emitted by
                        // the shim ahead of the walk (whole documents
                        // only; fragments never carry one).
                        compatMode = ns switch
                        {
                            1 => HtmlCompatMode.Quirks,
                            2 => HtmlCompatMode.LimitedQuirks,
                            _ => HtmlCompatMode.NoQuirks
                        };
                        break;
                    case 6:
                        var pending = stack.Pop();
                        Current.Add(new(pending.Kind, pending.Name, pending.Namespace, "", pending.Attributes, pending.Children));
                        break;
                }
                return 0;
            }
            catch { return 1; }
        }

        public int OnAttr(IntPtr ctx, IntPtr name, IntPtr value)
        {
            try { stack.Peek().Attributes.Add(new(Str(name), Str(value))); return 0; }
            catch { return 1; }
        }

        public ParsedHtml Build() => new(roots, [], compatMode);
        private static string Str(IntPtr pointer) => pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer) ?? "";
        private static string? MapNamespace(int ns) => ns switch { 1 => HtmlNamespace, 2 => SvgNamespace, 3 => MathMlNamespace, _ => null };
    }
}

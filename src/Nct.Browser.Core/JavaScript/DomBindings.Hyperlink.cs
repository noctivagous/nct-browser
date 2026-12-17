using System.Text;
using Nct.Browser.Core;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

// T3: HTMLHyperlinkElementUtils for a/area, backed by the shared
// UrlState parser/serializer (UrlModel.cs). The census URL
// cluster (~858x origin undefined, ~574x protocol undefined,
// 696x href mismatch, all in url/a-element*.html) is one
// mechanism: anchors/areas registered only reflected attributes,
// so every decomposition read fell through to undefined, and
// anchor href resolved through .NET Uri instead of the WHATWG
// serialization the URL constructor already uses.
partial class DomBindings
{
    private static bool IsHyperlinkElement(BrowserDocument.Node node) =>
        node.Name is "a" or "area";

    // The element's URL: the href content attribute resolved
    // against the document base. Null with no href attribute or
    // when resolution fails (setters then no-op; getters read
    // the absent shape).
    private static UrlState? AnchorUrl(Target target)
    {
        var attribute = target.Node.GetAttribute("href");
        if (attribute is null) return null;
        var parsed = UrlState.TryParse(attribute, target.Bindings.DocumentBaseUrl(target));
        if (parsed is not null && LegacyDocumentEncoding(target) is { } encoding)
            ApplyLegacyQuery(parsed, attribute, encoding);
        return parsed;
    }

    // F5: the document encoding for URL purposes (the <meta
    // charset> sniff; the WPT legacy-encoder files drive <a>
    // query encoding through it). Detached trees keep UTF-8
    // (createHTMLDocument/DOMParser documents); a shadow-tree
    // anchor climbs to its host's page. Only big5 and
    // iso-2022-jp take the legacy path -- every other label
    // (including windows-1252 and friends) keeps the UTF-8
    // query the parser already produced.
    private static string? LegacyDocumentEncoding(Target target)
    {
        var bindings = target.Bindings;
        // The node document governs (a page-created anchor still
        // reads the page encoding while detached -- the WPT
        // shape); detached and child documents stay UTF-8.
        if (bindings.DocumentKeyOf(target.Node) != "") return null;
        var document = bindings.DocOfNode(target.Node);
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element
                || !string.Equals(node.Name, "meta", StringComparison.OrdinalIgnoreCase))
                continue;
            var charset = node.GetAttribute("charset");
            if (string.IsNullOrEmpty(charset)) continue;
            if (!TextEncodings.TryResolveLabel(charset, out var info)) return null;
            return info.CanonicalName is "big5" or "iso-2022-jp" ? info.CanonicalName : null;
        }
        return null;
    }

    // F5: re-encodes the query with the document encoding. The
    // raw query substring comes from the href attribute (never
    // from Uri's UTF-8 query: decoding then re-encoding would
    // corrupt valid triplets). Each code point: ASCII through
    // the query percent-encode set (C0/space/DQUOTE/#/</>/DEL
    // -> %XX uppercase, '%' and every other ASCII byte raw);
    // non-ASCII through the legacy encoder (error -> NCR of the
    // reported code point, NCR chars through the strict set).
    // The pair list keeps the standard parse (searchParams.get
    // stays Unicode); only the serialized RawQuery carries the
    // legacy bytes.
    private static void ApplyLegacyQuery(UrlState parsed, string attribute, string encoding)
    {
        var qi = attribute.IndexOf('?');
        var hi = attribute.IndexOf('#');
        if (qi < 0 || (hi >= 0 && qi > hi)) return;
        var raw = hi < 0 ? attribute[(qi + 1)..] : attribute[(qi + 1)..hi];
        var sb = new StringBuilder(raw.Length + 16);
        if (encoding == "big5")
            EncodeBig5Query(raw, sb);
        else
            EncodeIso2022JpQuery(raw, sb);
        parsed.Params.RawQuery = sb.ToString();
    }

    private static int QueryCodePointAt(string raw, int i, out int units)
    {
        var c = raw[i];
        if (char.IsHighSurrogate(c) && i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
        {
            units = 2;
            return char.ConvertToUtf32(raw, i);
        }
        units = 1;
        return c;
    }

    private static void EncodeBig5Query(string raw, StringBuilder sb)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < raw.Length;)
        {
            var cp = QueryCodePointAt(raw, i, out var units);
            bytes.Clear();
            if (LegacyQueryEncoders.TryEncodeBig5(cp, bytes))
                LegacyQueryEncoders.AppendQueryBytes(sb, bytes);
            else
                LegacyQueryEncoders.AppendNcr(sb, cp);
            i += units;
        }
    }

    private static void EncodeIso2022JpQuery(string raw, StringBuilder sb)
    {
        var encoder = new LegacyQueryEncoders.Iso2022JpEncoder();
        var bytes = new List<byte>();
        for (var i = 0; i < raw.Length;)
        {
            var cp = QueryCodePointAt(raw, i, out var units);
            bytes.Clear();
            var ok = encoder.EncodeCodePoint(cp, bytes, out var error);
            // Error bytes carry the jis0208-exit transition;
            // the NCR follows it.
            LegacyQueryEncoders.AppendQueryBytes(sb, bytes);
            if (!ok)
                LegacyQueryEncoders.AppendNcr(sb, error);
            i += units;
        }
        bytes.Clear();
        encoder.Flush(bytes);
        LegacyQueryEncoders.AppendQueryBytes(sb, bytes);
    }

    private static IntPtr GetAnchorPart(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsHyperlinkElement(target.Node)) return JSValueMakeUndefined(ctx);
        var name = FromName(propertyName);
        if (name == "href")
        {
            var attribute = target.Node.GetAttribute("href");
            if (attribute is null) return MakeString(ctx, "");
            // WHATWG href: the serialized resolution, or the input
            // when it does not resolve (not the .NET Uri shape).
            return MakeString(ctx, AnchorUrl(target)?.Href ?? attribute);
        }
        var url = AnchorUrl(target);
        // A5: the failure shape, measured against Chrome 158 (no
        // href, or an href unresolvable against the base): every
        // part getter reads "", except protocol, which reads ":".
        // (T3's origin-"null" shape holds only for a successfully
        // parsed opaque origin such as mailto:, never for failure.)
        // The href getter above already passes the attribute
        // through verbatim on failure.
        if (url is null) return MakeString(ctx, name == "protocol" ? ":" : "");
        return MakeString(ctx, url.GetPart(name) ?? "");
    }

    private static bool SetAnchorPart(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsHyperlinkElement(target.Node)) return false;
        var text = ToManagedString(ctx, value);
        var name = FromName(propertyName);
        if (name == "href")
            return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "href", text));
        var url = AnchorUrl(target);
        if (url is null) return true;
        if (!url.TrySetPart(name, text)) return true;
        var href = url.Href;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "href", href));
    }
}

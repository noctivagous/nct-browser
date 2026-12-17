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
        return UrlState.TryParse(attribute, target.Bindings.DocumentBaseUrl(target));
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

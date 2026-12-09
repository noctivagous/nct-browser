using Nct.Browser.Core.JavaScript;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>The host side of the CSS Font Loading API for one page
/// context: the bindings' IFontLoadingBridge over the context's
/// FontFaceSet. Decoding and registration stay here (Skia and
/// FontResolver live in Rendering); the bindings only drive fetches
/// through the page's checked script transport and read the set.</summary>
internal sealed class PageFontBridge(PageContext context) : IFontLoadingBridge
{
    public IReadOnlyList<IFontFaceHandle> Snapshot() =>
        context.Fonts.Snapshot().Cast<IFontFaceHandle>().ToArray();

    public bool Contains(IFontFaceHandle handle) =>
        handle is PageFontFace face && context.Fonts.Contains(face);

    public bool Adopt(IFontFaceHandle handle) =>
        handle is PageFontFace face && context.Fonts.Insert(face);

    public IFontFaceHandle Add(string family, string source, int weightMin, int weightMax, string style) =>
        context.Fonts.Add(family, source, weightMin, weightMax, style);

    public bool Remove(IFontFaceHandle handle) =>
        handle is PageFontFace face && context.Fonts.Remove(face);

    public void Clear() => context.Fonts.Clear();

    public void MarkLoading(IFontFaceHandle handle)
    {
        if (handle is PageFontFace face) context.Fonts.MarkLoading(face);
    }

    public string? RegisterBytes(IFontFaceHandle handle, byte[] bytes)
    {
        if (handle is not PageFontFace face || !context.Fonts.Contains(face))
            return "the face is no longer in this document's font set.";
        SKTypeface? typeface;
        try
        {
            typeface = WebFontDecode.TypefaceFromBytes(bytes);
        }
        catch (Exception ex)
        {
            context.Fonts.MarkError(face, ex.Message);
            return ex.Message;
        }
        if (typeface is null)
        {
            const string error = "the font data did not decode";
            context.Fonts.MarkError(face, error);
            return error;
        }
        FontResolver.RegisterWebFont(context, face.Family, face.WeightMin, face.WeightMax, face.Style, typeface, face.UnicodeRange);
        context.Fonts.MarkLoaded(face, typeface);
        return null;
    }

    public void MarkError(IFontFaceHandle handle, string error)
    {
        if (handle is PageFontFace face) context.Fonts.MarkError(face, error);
    }

    public bool HasPending() => context.Fonts.HasPending();
}

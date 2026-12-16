using Nct.Browser.Core.Debug;
using SkiaSharp;

namespace Nct.Browser.App.Shell;

/// <summary>Skia-side access to the bundled house typefaces. MAUI controls
/// resolve the bundled variable fonts by alias (see MauiProgram and
/// NctSkin.FontDisplay/FontUi/FontMono), but SKTypeface.FromFamilyName
/// only sees fonts installed on the machine — on a stock rig none of
/// the contract faces is installed. The same files are therefore also
/// embedded as resources (see the .csproj) and loaded here once per
/// family for the Skia-drawn surfaces (vertical text, vertical tabs).
/// A variable font carries its full weight range in one file behind a
/// single default (Regular) instance, so a bold request against a
/// bundled family is reported back through fakeBold: the caller sets
/// SKFont.Embolden to keep the design's semibold/bold emphasis.
/// Families outside the bundle (notably the Segoe UI Symbol glyph face)
/// keep the machine-font path. Returned typefaces are app-lifetime
/// shared instances and must not be disposed by callers.</summary>
internal static class NctFonts
{
    private static readonly Lazy<SKTypeface> Display = new(() => Load("Nct.Browser.App.Fonts.SpaceGrotesk.ttf"));
    private static readonly Lazy<SKTypeface> Ui = new(() => Load("Nct.Browser.App.Fonts.Inter.ttf"));
    private static readonly Lazy<SKTypeface> Mono = new(() => Load("Nct.Browser.App.Fonts.JetBrainsMono.ttf"));
    private static readonly Lazy<SKTypeface> MonoItalic = new(() => Load("Nct.Browser.App.Fonts.JetBrainsMonoItalic.ttf"));

    private static SKTypeface Load(string resource)
    {
        try
        {
            using var stream = typeof(NctFonts).Assembly.GetManifestResourceStream(resource);
            if (stream is not null)
            {
                using var data = SKData.Create(stream);
                if (SKTypeface.FromData(data) is { } face)
                {
                    BrowserDebugLog.Log("skin", $"bundled face loaded: {resource} -> {face.FamilyName}");
                    return face;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            BrowserDebugLog.Log("skin", $"bundled face failed: {resource}: {ex.Message}");
        }
        BrowserDebugLog.Log("skin", $"bundled face missing, using Default: {resource}");
        return SKTypeface.Default;
    }

    public static SKTypeface Resolve(string family, bool bold, bool italic, out bool fakeBold)
    {
        fakeBold = false;
        if (family == NctSkin.FontDisplay)
        {
            fakeBold = bold;
            return Display.Value;
        }
        if (family == NctSkin.FontUi)
        {
            fakeBold = bold;
            return Ui.Value;
        }
        if (family == NctSkin.FontMono)
        {
            fakeBold = bold;
            return italic ? MonoItalic.Value : Mono.Value;
        }
        return SKTypeface.FromFamilyName(family,
            new SKFontStyle(
                bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright)) ?? SKTypeface.Default;
    }
}

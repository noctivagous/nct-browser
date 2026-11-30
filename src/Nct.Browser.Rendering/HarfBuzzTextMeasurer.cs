using Nct.Layout;
using Nct.Layout.Browser;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Nct.Browser.Rendering;

/// <summary>
/// The host text measurer: real shaping through HarfBuzz (via SkiaSharp's shaper)
/// against a platform typeface. Advances come from the shaped result; line height
/// and baseline come from the font's metrics, matching the painter's convention.
/// </summary>
public sealed class HarfBuzzTextMeasurer : ITextMeasurer, IDisposable
{
    private readonly SKTypeface typeface;
    private readonly SKShaper shaper;

    public HarfBuzzTextMeasurer(string fontFamily = "Arial")
    {
        typeface = SKFontManager.Default.MatchFamily(fontFamily) ?? SKTypeface.Default;
        shaper = new SKShaper(typeface);
    }

    public TextMeasure Measure(string text, double fontSize)
    {
        using var font = new SKFont(typeface, (float)fontSize);
        var metrics = font.Metrics;
        double height = metrics.Descent - metrics.Ascent;
        double baseline = -metrics.Ascent;
        if (string.IsNullOrEmpty(text)) return new(new Size(0, height), baseline);
        var result = shaper.Shape(text, font);
        return new(new Size(result.Width, height), baseline);
    }

    public void Dispose()
    {
        shaper.Dispose();
        typeface.Dispose();
    }
}

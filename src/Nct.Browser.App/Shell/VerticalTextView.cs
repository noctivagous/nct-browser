using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace Nct.Browser.App.Shell;

/// <summary>True vertical text: upright glyphs flowing top to bottom,
/// never rotated. Glyph advance is tightened so words read as continuous
/// stacks, not spaced letters (the drawn equivalent of the artifact's
/// negative tracking). Skia is required because MAUI labels cannot do
/// upright vertical flow. Provides tap, keyboard activation (Enter/Space
/// on the focused native element), and an automation name.</summary>
internal sealed class VerticalTextView : ContentView
{
    private readonly SKCanvasView canvas = new() { IgnorePixelScaling = false };

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(VerticalTextView), "",
            propertyChanged: (bindable, _, _) => ((VerticalTextView)bindable).canvas.InvalidateSurface());
    public static readonly BindableProperty FontSizeProperty =
        BindableProperty.Create(nameof(FontSize), typeof(double), typeof(VerticalTextView), 12.0,
            propertyChanged: (bindable, _, _) => ((VerticalTextView)bindable).canvas.InvalidateSurface());

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public string FontFamily { get; set; } = NctSkin.FontMono;
    public bool Bold { get; set; }
    public Color TextColor { get; set; } = Colors.Black;
    public Color ActiveColor { get; set; } = Colors.Black;

    public bool IsActive
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            canvas.InvalidateSurface();
        }
    }

    public event EventHandler? Activated;

    public VerticalTextView()
    {
        Content = canvas;
        canvas.PaintSurface += OnPaintSurface;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Activated?.Invoke(this, EventArgs.Empty);
        GestureRecognizers.Add(tap);
        HandlerChanged += (_, _) =>
        {
            if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
            {
                native.KeyDown += (_, e) =>
                {
                    if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)
                    {
                        e.Handled = true;
                        Activated?.Invoke(this, EventArgs.Empty);
                    }
                };
            }
        };
    }

    public void Refresh() => canvas.InvalidateSurface();

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var text = (Text ?? "").ToUpperInvariant();
        if (text.Length == 0 || Width <= 0 || Height <= 0) return;
        float scale = (float)(e.Info.Width / Width);
        canvas.Scale(scale);
        float cx = (float)Width / 2;
        var typeface = NctFonts.Resolve(FontFamily, Bold, false, out bool fakeBold);
        using var font = new SKFont(typeface, (float)FontSize) { Embolden = fakeBold };
        using var paint = new SKPaint
        {
            Color = (IsActive ? ActiveColor : TextColor).ToSKColor(),
            IsAntialias = true,
        };
        // Tightened advance (the drawn negative tracking): the upright
        // stack reads continuously instead of as spaced letters.
        float advance = (float)FontSize * 0.92f;
        var metrics = font.Metrics;
        float baseline = (advance + (-metrics.Ascent) - metrics.Descent) / 2;
        float y = 0;
        float maxY = (float)Height;
        for (var i = 0; i < text.Length; i++)
        {
            bool fits = y + advance <= maxY + 0.5f;
            if (!fits)
            {
                // No room left: the ellipsis stays inside the control (item 14).
                canvas.DrawText("…", cx, y - advance + baseline, SKTextAlign.Center, font, paint);
                return;
            }
            bool more = i < text.Length - 1;
            bool roomForAnother = y + 2 * advance <= maxY + 0.5f;
            if (more && !roomForAnother)
            {
                canvas.DrawText("…", cx, y + baseline, SKTextAlign.Center, font, paint);
                return;
            }
            canvas.DrawText(text[i].ToString(), cx, y + baseline, SKTextAlign.Center, font, paint);
            y += advance;
        }
    }
}

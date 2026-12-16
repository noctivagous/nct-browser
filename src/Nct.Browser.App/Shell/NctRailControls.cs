using Microsoft.Maui.Controls.Shapes;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace Nct.Browser.App.Shell;

/// <summary>A menu-rail item: outlined box (light outline, strong border on
/// hover) with horizontal or true-vertical text. Vertical text is ALL CAPS
/// in the UI sans at medium weight — deliberately different from vertical
/// tabs (mono, heavier). Activates on tap, Enter, or Space when focused.</summary>
internal sealed class NctRailButton : ContentView
{
    private readonly Border frame = new()
    {
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = 3 },
        Padding = 2,
    };
    private readonly VerticalTextView vertical = new();
    private readonly Label horizontal = new() { VerticalOptions = LayoutOptions.Center };
    private bool hover;

    public event EventHandler? Clicked;

    public NctRailButton()
    {
        vertical.FontFamily = NctSkin.FontUi;
        vertical.Bold = false;
        vertical.FontSize = 12.5;
        horizontal.FontFamily = NctSkin.FontUi;
        horizontal.FontSize = 12.5;
        Content = frame;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Clicked?.Invoke(this, EventArgs.Empty);
        GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { hover = true; Refresh(); };
        pointer.PointerExited += (_, _) => { hover = false; Refresh(); };
        GestureRecognizers.Add(pointer);
        HandlerChanged += (_, _) =>
        {
            if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
            {
                native.IsTabStop = true;
                native.KeyDown += (_, e) =>
                {
                    if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)
                    {
                        e.Handled = true;
                        Clicked?.Invoke(this, EventArgs.Empty);
                    }
                };
            }
        };
        Refresh();
    }

    public bool Brand { get; set; }
    public bool Vertical { get; set; } = true;
    public bool Selected { get; set; }

    private string label = "";
    public string Label
    {
        get => label;
        set
        {
            label = value;
            var text = Vertical ? value.ToUpperInvariant() : value;
            vertical.Text = text;
            horizontal.Text = text;
            AutomationProperties.SetName(this, value);
            ToolTipProperties.SetText(this, value);
        }
    }

    public void Refresh()
    {
        frame.Content = Vertical ? (View)vertical : horizontal;
        frame.Background = Brand ? NctSkin.B("NctPrimaryBrush")
            : Selected ? NctSkin.B("NctBtnActiveBrush")
            : hover ? NctSkin.B("NctBtnHoverBrush") : Brush.Transparent;
        frame.Stroke = hover || Selected ? Colors.Black : NctSkin.Muted;
        vertical.TextColor = Brand ? NctSkin.GreenT : NctSkin.Ink;
        vertical.ActiveColor = NctSkin.GreenT;
        horizontal.TextColor = Brand ? NctSkin.GreenT : NctSkin.Ink;
        horizontal.FontAttributes = Brand || Selected ? FontAttributes.Bold : FontAttributes.None;
        if (Brand)
        {
            horizontal.FontFamily = NctSkin.FontDisplay;
            horizontal.CharacterSpacing = 3;
            vertical.FontFamily = NctSkin.FontDisplay;
        }
        frame.Padding = Vertical ? new Thickness(8, 12) : new Thickness(5, 5);
        frame.MinimumHeightRequest = 30;
        if (Vertical)
        {
            // The Skia canvas has no intrinsic size: without an explicit
            // size it lays out at zero and the upright text never paints.
            vertical.WidthRequest = 30;
            vertical.HeightRequest = Brand ? 96 : 120;
        }
        else
        {
            vertical.WidthRequest = -1;
            vertical.HeightRequest = -1;
        }
    }
}

/// <summary>A vertical-tab plate: chamfered top-left corner, vertical mono
/// ALL-CAPS title, and status elements (pin square, 7px glowing LED, mute)
/// — no favicon box. The rail scrolls; tabs keep their height. Active title
/// is green-tinted. Tap selects; right-click opens the tab menu;
/// middle-click closes.</summary>
internal sealed class NctVerticalTab : ContentView
{
    private readonly SKCanvasView canvas = new() { IgnorePixelScaling = false };
    private bool hover;

    public event EventHandler? Selected;
    public event EventHandler? Closed;
    public event EventHandler? ContextRequested;

    public string Title { get; set; } = "";
    public bool IsActive { get; set; }
    public bool IsPinned { get; set; }
    public bool IsMuted { get; set; }
    public SKColor Led { get; set; } = SKColors.Transparent;

    public NctVerticalTab()
    {
        WidthRequest = 47;
        HeightRequest = 148;
        Content = canvas;
        canvas.PaintSurface += OnPaintSurface;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Selected?.Invoke(this, EventArgs.Empty);
        GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { hover = true; canvas.InvalidateSurface(); };
        pointer.PointerExited += (_, _) => { hover = false; canvas.InvalidateSurface(); };
        GestureRecognizers.Add(pointer);
        HandlerChanged += (_, _) =>
        {
            if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
            {
                native.IsTabStop = true;
                native.KeyDown += (_, e) =>
                {
                    if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)
                    {
                        e.Handled = true;
                        Selected?.Invoke(this, EventArgs.Empty);
                    }
                };
                native.PointerPressed += (_, e) =>
                {
                    if (e.GetCurrentPoint(native).Properties.IsMiddleButtonPressed)
                    {
                        e.Handled = true;
                        Closed?.Invoke(this, EventArgs.Empty);
                    }
                    else if (e.GetCurrentPoint(native).Properties.IsRightButtonPressed)
                    {
                        ContextRequested?.Invoke(this, EventArgs.Empty);
                    }
                };
            }
        };
    }

    public void Refresh(string automationName)
    {
        AutomationProperties.SetName(this, automationName);
        ToolTipProperties.SetText(this, Title);
        canvas.InvalidateSurface();
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (Width <= 0 || Height <= 0) return;
        float scale = (float)(e.Info.Width / Width);
        canvas.Scale(scale);
        float w = (float)Width, h = (float)Height;
        float chamfer = (float)NctSkin.TabChamfer;

        using var path = new SKPath();
        path.MoveTo(chamfer, 0);
        path.LineTo(w - 0.5f, 0);
        path.LineTo(w - 0.5f, h - 0.5f);
        path.LineTo(0.5f, h - 0.5f);
        path.LineTo(0.5f, chamfer);
        path.Close();

        var top = (IsActive ? NctSkin.C("NctActive") : NctSkin.C("NctHover")).ToSKColor();
        var bottom = NctSkin.C("NctChrome2").ToSKColor();
        if (NctSkin.IsDark)
        {
            top = IsActive ? new SKColor(0x15, 0x15, 0x15) : new SKColor(0x1F, 0x1F, 0x1F);
            bottom = IsActive ? new SKColor(0x0A, 0x0A, 0x0A) : new SKColor(0x12, 0x12, 0x12);
        }
        else if (!IsActive)
        {
            top = new SKColor(0xFD, 0xFD, 0xFD);
            bottom = new SKColor(0xDC, 0xDC, 0xDC);
        }
        else
        {
            top = new SKColor(0xFF, 0xFF, 0xFF);
            bottom = new SKColor(0xEC, 0xEC, 0xEC);
        }
        if (hover && !IsActive)
        {
            top = NctSkin.IsDark ? new SKColor(0x40, 0x40, 0x40) : new SKColor(0xFF, 0xFF, 0xFF);
            bottom = NctSkin.IsDark ? new SKColor(0x30, 0x30, 0x30) : new SKColor(0xE8, 0xE8, 0xE8);
        }
        using var fill = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, h),
                [top, bottom], [0, 1], SKShaderTileMode.Clamp),
            IsAntialias = true,
        };
        canvas.DrawPath(path, fill);
        if (IsActive)
        {
            // Sunken active plate with the green edge on the rail side.
            using var edge = new SKPaint { Color = NctSkin.Green.ToSKColor(), IsAntialias = true };
            canvas.DrawRect(w - 4, 1, 3, h - 2, edge);
        }
        using var stroke = new SKPaint
        {
            Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true,
        };
        canvas.DrawPath(path, stroke);

        // Status strip along the bottom: pin square, LED, mute.
        float statusY = h - 18;
        float sx = 7;
        if (IsPinned)
        {
            using var pin = new SKPaint { Color = NctSkin.GreenT.ToSKColor(), IsAntialias = true };
            canvas.DrawRect(sx, statusY + 2, 7, 7, pin);
            sx += 12;
        }
        if (Led != SKColors.Transparent)
        {
            using var glow = new SKPaint { Color = new SKColor(Led.Red, Led.Green, Led.Blue, 90), IsAntialias = true };
            canvas.DrawCircle(sx + 3.5f, statusY + 5.5f, 6, glow);
            using var dot = new SKPaint { Color = Led, IsAntialias = true };
            canvas.DrawCircle(sx + 3.5f, statusY + 5.5f, 3.5f, dot);
            sx += 12;
        }
        if (IsMuted)
        {
            var typeface = NctFonts.Resolve(NctSkin.FontMono, false, false, out _);
            using var font = new SKFont(typeface, 9);
            using var paint = new SKPaint { Color = NctSkin.Muted.ToSKColor(), IsAntialias = true };
            canvas.DrawText("M", sx, statusY + 10, SKTextAlign.Left, font, paint);
        }

        // Title: true vertical flow, mono caps, tight stack, ellipsis inside.
        var title = (Title ?? "").ToUpperInvariant();
        if (title.Length == 0) return;
        var face = NctFonts.Resolve(NctSkin.FontMono, bold: true, italic: false, out bool fakeBold);
        using var titleFont = new SKFont(face, 11.5f) { Embolden = fakeBold };
        using var titlePaint = new SKPaint
        {
            Color = (IsActive ? NctSkin.GreenT : NctSkin.Ink).ToSKColor(),
            IsAntialias = true,
        };
        float advance = 11.5f * 0.92f;
        var metrics = titleFont.Metrics;
        float baseline = (advance + (-metrics.Ascent) - metrics.Descent) / 2;
        float cx = w / 2;
        float y = 6;
        float maxY = statusY - 4;
        for (var i = 0; i < title.Length; i++)
        {
            bool fits = y + advance <= maxY + 0.5f;
            if (!fits)
            {
                canvas.DrawText("…", cx, y - advance + baseline, SKTextAlign.Center, titleFont, titlePaint);
                return;
            }
            bool more = i < title.Length - 1;
            if (more && y + 2 * advance > maxY + 0.5f)
            {
                canvas.DrawText("…", cx, y + baseline, SKTextAlign.Center, titleFont, titlePaint);
                return;
            }
            canvas.DrawText(title[i].ToString(), cx, y + baseline, SKTextAlign.Center, titleFont, titlePaint);
            y += advance;
        }
    }
}

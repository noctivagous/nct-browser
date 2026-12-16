using Microsoft.Maui.Controls.Shapes;

namespace Nct.Browser.App.Shell;

/// <summary>Code-side access to the NCT house skin (Shell/NctSkin.xaml).
/// Font faces are the bundled house typefaces (Resources/Fonts, MAUI
/// aliases registered in MauiProgram): Space Grotesk for the
/// wordmark/display face, Inter for UI text, JetBrains Mono for mono.
/// All three are SIL OFL variable distributions from the google/fonts
/// repository. Skia-drawn surfaces resolve the same files through
/// Shell/NctFonts; a fallback stack remains for genuinely missing
/// glyphs only (FontSymbol, below).</summary>
internal static class NctSkin
{
    public const string FontDisplay = "SpaceGrotesk";
    public const string FontUi = "Inter";
    public const string FontMono = "JetBrainsMono";

    /// <summary>Face for single-glyph symbols (star, lock, folder, pins,
    /// arrows). Segoe UI itself lacks them and the platform does not fall
    /// back automatically; Segoe UI Symbol is installed on this machine.</summary>
    public const string FontSymbol = "Segoe UI Symbol";

    public const double LabelSize = 10;
    public const double TextBase = 13;
    public const double TabText = 12.5;
    public const int RadiusControl = 3;
    public const int RadiusPanel = 6;
    public const double LedSize = 7;
    public const double RailNarrowWidth = 52;
    public const double MenuRailNarrowWidth = 46;
    public const double TabChamfer = 11;

    public static bool Compact { get; set; } = true;
    public static int BarPadding => Compact ? 5 : 8;
    public static int BarSpacing => Compact ? 4 : 8;

    public static bool IsDark =>
        Application.Current?.RequestedTheme == AppTheme.Dark;

    private static string Side(string key) => key + (IsDark ? "Dark" : "Light");

    public static Color C(string key) =>
        Application.Current?.Resources.TryGetValue(Side(key), out var value) == true && value is Color color
            ? color : Colors.Transparent;

    public static Brush? B(string key) =>
        Application.Current?.Resources.TryGetValue(Side(key), out var value) == true ? value as Brush : null;

    public static Color Ink => C("NctInk");
    public static Color Muted => C("NctMuted");
    public static Color LineStrong => C("NctLineStrong");
    public static Color Green => C("NctGreen");
    public static Color GreenT => C("NctGreenT");
    public static Color Blue => C("NctBlue");
    public static Color Amber => C("NctAmber");
    public static Color Red => C("NctRed");

    public static Shadow RaisedShadow() => new()
    {
        Offset = new Point(0, 2),
        Radius = 4,
        Opacity = IsDark ? 0.4f : 0.25f,
        Brush = Brush.Black,
    };

    public static void ApplyButton(Button button, bool primary = false)
    {
        button.FontFamily = FontUi;
        button.FontSize = TextBase;
        button.TextColor = primary ? GreenT : Ink;
        button.Background = B(primary ? "NctPrimaryBrush" : "NctBtnBrush");
        button.BorderColor = Colors.Black;
        button.BorderWidth = 1;
        button.CornerRadius = RadiusControl;
        button.Padding = new Thickness(7, 4);
        button.MinimumHeightRequest = 36;
        button.Shadow = RaisedShadow();
    }

    public static void ApplyField(Entry entry)
    {
        entry.FontFamily = FontMono;
        entry.FontSize = TextBase;
        entry.TextColor = Ink;
        entry.PlaceholderColor = Muted;
        entry.Background = B("NctFieldBrush");
    }

    public static Border Panel(bool primary = false) => new()
    {
        Background = B(primary ? "NctPrimaryBrush" : "NctGroupBrush"),
        Stroke = Colors.Black,
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = RadiusPanel },
        Shadow = RaisedShadow(),
    };

    /// <summary>Mono 10px uppercase caption with the green square marker,
    /// as a two-label row (square drawn by the caller or via prefix).</summary>
    public static Label Kicker(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontFamily = FontMono,
        FontSize = LabelSize,
        TextColor = Muted,
    };

    public static Label RailLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontFamily = FontMono,
        FontSize = LabelSize,
        TextColor = Muted,
        Padding = new Thickness(6, 4, 6, 2),
    };

    public static void ApplyPopover(Border border)
    {
        border.Background = B("NctPopBrush");
        border.Stroke = Colors.Black;
        border.StrokeThickness = 1;
        border.StrokeShape = new RoundRectangle { CornerRadius = RadiusPanel };
        border.Shadow = new Shadow { Offset = new Point(6, 8), Radius = 20, Opacity = 0.5f, Brush = Brush.Black };
        border.Padding = 14;
    }

    public static void ApplySuggestionRow(Border row, bool selected)
    {
        row.Background = selected
            ? new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5),
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromRgba(92, 184, 92, 71), 0f),
                    new(Color.FromRgba(92, 184, 92, 31), 1f),
                },
            }
            : Brush.Transparent;
        row.Stroke = Brush.Transparent;
        row.StrokeThickness = 0;
        row.StrokeShape = new RoundRectangle { CornerRadius = RadiusControl };
    }
}

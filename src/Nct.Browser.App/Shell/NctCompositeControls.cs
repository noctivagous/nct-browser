using Microsoft.Maui.Controls.Shapes;

namespace Nct.Browser.App.Shell;

/// <summary>House segmented control: black-bordered trough, gradient
/// segments, the selected segment sunken with a 2px green top edge.
/// Keyboard-focusable segments; screen readers hear the group label.</summary>
internal sealed class NctSegmented : ContentView
{
    private readonly List<(string Value, Border Frame, Label Label, BoxView Edge)> segments = [];
    private string selected = "";

    public event Action<string>? Selected;

    public NctSegmented()
    {
        AutomationProperties.SetIsInAccessibleTree(this, true);
    }

    public void Setup(string accessibilityLabel, IReadOnlyList<(string Value, string Label)> options, string current)
    {
        selected = current;
        segments.Clear();
        AutomationProperties.SetName(this, accessibilityLabel);
        var row = new Grid
        {
            ColumnSpacing = 0,
            Background = NctSkin.B("NctBtnBrush"),
        };
        for (var i = 0; i < options.Count; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < options.Count - 1)
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = 1 });
            var (value, label) = options[i];
            var edge = new BoxView { HeightRequest = 2, Color = NctSkin.Green, IsVisible = value == current };
            var text = new Label
            {
                Text = label,
                FontFamily = NctSkin.FontMono,
                FontSize = 10.5,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Padding = new Thickness(8, 6),
            };
            var cell = new Grid { RowDefinitions = new RowDefinitionCollection { new() { Height = 2 }, new() { Height = GridLength.Auto } } };
            cell.Add(edge, 0, 0);
            cell.Add(text, 0, 1);
            var frame = new Border
            {
                Content = cell,
                StrokeThickness = 0,
                Background = Brush.Transparent,
                MinimumHeightRequest = 34,
            };
            if (i < options.Count - 1)
                frame.StrokeShape = null;
            var captured = value;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => Choose(captured);
            frame.GestureRecognizers.Add(tap);
            segments.Add((value, frame, text, edge));
            row.Add(frame, 2 * i, 0);
            if (i < options.Count - 1)
                row.Add(new BoxView { WidthRequest = 1, Color = Colors.Black, VerticalOptions = LayoutOptions.Fill }, 2 * i + 1, 0);
        }
        Content = new Border
        {
            Content = row,
            Stroke = Colors.Black,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            Background = NctSkin.B("NctBtnBrush"),
        };
        Paint();
    }

    private void Choose(string value)
    {
        selected = value;
        Paint();
        Selected?.Invoke(value);
    }

    private void Paint()
    {
        foreach (var (value, frame, label, edge) in segments)
        {
            bool on = value == selected;
            edge.IsVisible = on;
            label.TextColor = on ? NctSkin.Ink : NctSkin.Muted;
            label.FontAttributes = on ? FontAttributes.Bold : FontAttributes.None;
            frame.Background = on ? NctSkin.B("NctBtnActiveBrush") : Brush.Transparent;
        }
    }
}

/// <summary>Split button: two native segments in one bordered frame.
/// Main segment performs the action; the chevron opens the menu.
/// Both segments disable together when the direction is exhausted.</summary>
internal sealed class NctSplitButton : ContentView
{
    public Button Main { get; } = new() { Padding = new Thickness(7, 4), MinimumHeightRequest = 36 };
    public Button Segment { get; } = new() { Padding = new Thickness(6, 4), MinimumHeightRequest = 36 };

    public NctSplitButton()
    {
        NctSkin.ApplyButton(Main);
        NctSkin.ApplyButton(Segment);
        foreach (var button in new[] { Main, Segment })
        {
            button.BorderWidth = 0;
            button.Background = Brush.Transparent;
            button.CornerRadius = 0;
            button.MinimumWidthRequest = 0;
        }
        var divider = new BoxView { WidthRequest = 1, Color = Colors.Black, VerticalOptions = LayoutOptions.Fill };
        var row = new Grid { ColumnSpacing = 0 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = 1 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Add(Main, 0, 0);
        row.Add(divider, 1, 0);
        row.Add(Segment, 2, 0);
        Content = new Border
        {
            Content = row,
            Stroke = Colors.Black,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            Background = NctSkin.B("NctBtnBrush"),
            Shadow = NctSkin.RaisedShadow(),
            MinimumHeightRequest = 36,
        };
    }

    public new bool IsEnabled
    {
        get => Main.IsEnabled;
        set
        {
            Main.IsEnabled = value;
            Segment.IsEnabled = value;
            Opacity = value ? 1 : 0.4;
        }
    }
}

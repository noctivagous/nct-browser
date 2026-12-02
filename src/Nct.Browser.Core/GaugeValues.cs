using System.Globalization;
using Nct.Layout.Browser;

namespace Nct.Browser.Core;

/// <summary>The value arithmetic of the two gauge elements,
/// &lt;progress&gt; and &lt;meter&gt;: attribute parsing and the
/// HTML clamping rules, shared by the host (painting, the control
/// snapshot) and the script bindings (the IDL attributes). The
/// values are derived from the element's attributes every time —
/// the elements carry no mutable value state of their own.</summary>
public static class GaugeValues
{
    private static double? Parse(BrowserDocument.Node node, string attribute)
    {
        var raw = node.GetAttribute(attribute);
        if (raw is null) return null;
        return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !double.IsNaN(value) ? value : null;
    }

    /// <summary>A progress element's numbers: Max is the parsed max
    /// when positive, else 1. Without a value attribute the element
    /// is indeterminate (Value and Position are null). Otherwise
    /// Value is clamped to [0, Max] and Position is Value / Max.</summary>
    public static (double? Value, double Max, double? Position) Progress(BrowserDocument.Node node)
    {
        double max = Parse(node, "max") is { } parsedMax && parsedMax > 0 ? parsedMax : 1;
        if (node.GetAttribute("value") is null) return (null, max, null);
        double value = Math.Clamp(Parse(node, "value") ?? 0, 0, max);
        return (value, max, value / max);
    }

    /// <summary>A meter element's numbers after the HTML clamping
    /// chain: max below min rises to min; low and high clamp into
    /// [min, max] and high below low rises to low; optimum defaults
    /// to the range midpoint and clamps into the range; the value
    /// defaults to 0 and clamps into the range.</summary>
    public static (double Value, double Min, double Max, double Low, double High, double Optimum) Meter(BrowserDocument.Node node)
    {
        double min = Parse(node, "min") ?? 0;
        double max = Parse(node, "max") ?? 1;
        if (max < min) max = min;
        double low = Math.Clamp(Parse(node, "low") ?? min, min, max);
        double high = Math.Clamp(Parse(node, "high") ?? max, min, max);
        if (high < low) high = low;
        double optimum = Math.Clamp(Parse(node, "optimum") ?? (min + max) / 2, min, max);
        double value = Math.Clamp(Parse(node, "value") ?? 0, min, max);
        return (value, min, max, low, high, optimum);
    }

    /// <summary>Which of the meter's three tones a value takes:
    /// "optimal", "suboptimal" or "least" (the even-less-good
    /// region). The optimum's own region is optimal; when the
    /// optimum sits in the middle region, both outer regions are
    /// suboptimal and there is no least region.</summary>
    public static string MeterTone(BrowserDocument.Node node)
    {
        var (value, _, _, low, high, optimum) = Meter(node);
        if (optimum < low)
            return value <= low ? "optimal" : value <= high ? "suboptimal" : "least";
        if (optimum > high)
            return value >= high ? "optimal" : value >= low ? "suboptimal" : "least";
        return value >= low && value <= high ? "optimal" : "suboptimal";
    }

    /// <summary>The meter's fill fraction in [0, 1] (a zero-width
    /// range fills completely when the value reaches it).</summary>
    public static double MeterFraction(BrowserDocument.Node node)
    {
        var (value, min, max, _, _, _) = Meter(node);
        return max > min ? (value - min) / (max - min) : 1;
    }
}

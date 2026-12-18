using System.Globalization;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

/// <summary>
/// CSS keyframes, the animation/transition timing model, and value
/// interpolation for CSS animations and transitions (Tier-3 rendering
/// slice). This file is deliberately dependency-light: parsing, the
/// Web Animations timing subset (delay / duration / iterations /
/// direction / fill), easing, and interpolation over the value
/// machinery that already exists (CssCalc lengths, CssColor, the
/// transform function lists CssTransform understands). Per-element
/// runtime state (which animations run, transition triggering) lives
/// in PageAnimations.cs; this file has no clock and no document.
///
/// Not covered (documented gaps vs the css-animations / css-transitions
/// WPT suites): @keyframes inside @media (gated only in the context-aware parse),
/// vendor-prefixed @-webkit-keyframes, iterationStart, timeline /
/// scroll-driven animations, composite modes, per-keyframe
/// timing-function overrides, linear() easing, jump-none/jump-both
/// steps, animation of CSS variables, and pseudo-element animations.
/// </summary>

/// <summary>One keyframe stop: an offset in [0,1] with its declarations
/// (property names normalized exactly like the cascade: ASCII-lowercased,
/// custom properties case-sensitive). Easing is the stop's own
/// `animation-timing-function` (null when the block declares none --
/// synthesis falls back to the animation-level easing); composite
/// has no CSS syntax and always reads "auto".</summary>
internal sealed record CssKeyframeStop(double Offset, Dictionary<string, string> Declarations, string? Easing, string Composite);

/// <summary>A parsed @keyframes rule: name plus stops sorted by offset.
/// Stops sharing an offset are merged (later declarations win per
/// property).</summary>
internal sealed record CssKeyframesRule(string Name, List<CssKeyframeStop> Stops);

/// <summary>Property-name normalization (mirrors the cascade: ASCII
/// lowercase, except case-sensitive custom properties).</summary>
internal static class CssPropName
{
    public static string Normalize(string property) =>
        property.StartsWith("--", StringComparison.Ordinal) ? property : property.ToLowerInvariant();
}

/// <summary>Parses @keyframes rules out of raw stylesheet text. The
/// engine's own stylesheet parser skips @keyframes with a diagnostic,
/// so the host collects them here from the same text it hands the
/// engine (stylesheet text and fetched CSS alike).</summary>
internal static class KeyframesParser
{
    public static List<CssKeyframesRule> Parse(string css) => ParseCore(css, null);

    /// <summary>Parses @keyframes under a conditional context
    /// (section 197): the context of the sheet the text came
    /// from -- the composed @import conditions it was fetched
    /// under -- gates the whole text, and @media / @supports
    /// blocks inside the text gate the keyframes they wrap,
    /// evaluated against the page's media context. The
    /// context-free Parse keeps the historical behaviour for
    /// callers that have no context to offer.</summary>
    public static List<CssKeyframesRule> Parse(string css, CssImportRule? context, CssMediaContext mediaContext)
    {
        if (context?.Supports is { Satisfied: false }) return [];
        if (context?.Media is { } media && !mediaContext.Matches(media)) return [];
        return ParseCore(css, mediaContext);
    }

    private static List<CssKeyframesRule> ParseCore(string css, CssMediaContext? mediaContext)
    {
        var result = new List<CssKeyframesRule>();
        if (string.IsNullOrEmpty(css)) return result;
        int i = 0;
        while (i < css.Length)
        {
            int at = IndexOfInsensitive(css, "@keyframes", i);
            int atW = IndexOfInsensitive(css, "@-webkit-keyframes", i);
            if (mediaContext is not null)
            {
                // A conditional block that opens before the next
                // @keyframes is handled first: entered when its
                // condition holds (the continuing scan finds the
                // keyframes inside), skipped whole when it does
                // not. Nested wrappers compose the same way, one
                // level per pass of the scan.
                int atM = FindWrapper(css, "@media", i);
                int atS = FindWrapper(css, "@supports", i);
                int wrapper = atM < 0 ? atS : atS < 0 ? atM : Math.Min(atM, atS);
                int nextKf = at < 0 ? atW : atW < 0 ? at : Math.Min(at, atW);
                if (wrapper >= 0 && (nextKf < 0 || wrapper < nextKf))
                {
                    bool isMedia = wrapper == atM;
                    i = wrapper + (isMedia ? "@media".Length : "@supports".Length);
                    int preludeStart = i;
                    while (i < css.Length && css[i] != '{' && css[i] != ';')
                    {
                        if (css[i] is '"' or '\'') SkipString(css, ref i);
                        else i++;
                    }
                    if (i >= css.Length || css[i] == ';') { if (i < css.Length) i++; continue; }
                    var prelude = css[preludeStart..i].Trim();
                    bool holds = isMedia
                        ? CssStylesheetParser.TryParseMediaCondition(prelude) is { } condition && mediaContext.Matches(condition)
                        : CssSupports.Evaluate(prelude, static _ => { }).Satisfied;
                    i++; // consume '{'
                    if (holds) continue;
                    int skipDepth = 1;
                    while (i < css.Length && skipDepth > 0)
                    {
                        if (css[i] is '"' or '\'') SkipString(css, ref i);
                        else { if (css[i] == '{') skipDepth++; else if (css[i] == '}') skipDepth--; i++; }
                    }
                    continue;
                }
            }
            if (at < 0 && atW < 0) break;
            // Prefer whichever comes first; vendor-prefixed rules are
            // carried under their unprefixed name (a documented
            // approximation: authors repeat the same stops).
            bool webkit;
            if (at >= 0 && (atW < 0 || at < atW)) { webkit = false; i = at + "@keyframes".Length; }
            else { webkit = true; i = atW + "@-webkit-keyframes".Length; }
            SkipWhitespace(css, ref i);
            int nameStart = i;
            while (i < css.Length && !char.IsWhiteSpace(css[i]) && css[i] != '{') i++;
            var name = css[nameStart..i].Trim().Trim('"', '\'');
            SkipWhitespace(css, ref i);
            if (i >= css.Length || css[i] != '{' || name.Length == 0) continue;
            i++;
            int depth = 1, blockStart = i;
            while (i < css.Length && depth > 0)
            {
                if (css[i] is '"' or '\'') SkipString(css, ref i);
                else { if (css[i] == '{') depth++; else if (css[i] == '}') depth--; i++; }
            }
            var block = css[blockStart..(depth == 0 ? i - 1 : i)];
            _ = webkit;
            result.Add(new(name, ParseStops(block)));
        }
        return result;
    }

    /// <summary>The next occurrence of a conditional at-rule
    /// name that is followed by a prelude delimiter (whitespace,
    /// '(' or '{'), so a longer identifier that merely starts
    /// with the name does not count.</summary>
    private static int FindWrapper(string text, string name, int start)
    {
        int i = start;
        while (true)
        {
            int at = IndexOfInsensitive(text, name, i);
            if (at < 0) return -1;
            int after = at + name.Length;
            if (after >= text.Length || char.IsWhiteSpace(text[after]) || text[after] is '(' or '{') return at;
            i = after;
        }
    }

    private static List<CssKeyframeStop> ParseStops(string block)
    {
        var byOffset = new SortedDictionary<double, Dictionary<string, string>>();
        int i = 0;
        while (i < block.Length)
        {
            while (i < block.Length && char.IsWhiteSpace(block[i])) i++;
            if (i >= block.Length) break;
            int selStart = i;
            while (i < block.Length && block[i] != '{') i++;
            if (i >= block.Length) break;
            var selector = block[selStart..i].Trim();
            i++;
            int depth = 1, declStart = i;
            while (i < block.Length && depth > 0)
            {
                if (block[i] is '"' or '\'') SkipString(block, ref i);
                else { if (block[i] == '{') depth++; else if (block[i] == '}') depth--; i++; }
            }
            var declarations = ParseDeclarations(block[declStart..(depth == 0 ? i - 1 : i)]);
            foreach (var offset in ParseSelectors(selector))
            {
                if (!byOffset.TryGetValue(offset, out var merged)) byOffset[offset] = merged = new(StringComparer.Ordinal);
                foreach (var (property, value) in declarations) merged[property] = value;
            }
        }
        return byOffset.Select(kv => new CssKeyframeStop(kv.Key, kv.Value,
            kv.Value.TryGetValue("animation-timing-function", out var easing)
                && TimingFunction.TryParseEasing(easing, out _, out var normalized) ? normalized : null,
            "auto")).ToList();
    }

    private static List<double> ParseSelectors(string selector)
    {
        var offsets = new List<double>();
        foreach (var part in selector.Split(','))
        {
            var token = part.Trim().ToLowerInvariant();
            if (token == "from") offsets.Add(0);
            else if (token == "to") offsets.Add(1);
            else if (token.EndsWith('%') && double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                offsets.Add(Math.Clamp(pct / 100, 0, 1));
        }
        return offsets;
    }

    internal static string NormalizeProperty(string property) => CssPropName.Normalize(property);

    internal static Dictionary<string, string> ParseDeclarations(string block)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in SplitTopLevel(block, ';'))
        {
            var declaration = part.Trim();
            if (declaration.Length == 0) continue;
            int colon = declaration.IndexOf(':');
            if (colon < 1) continue;
            var property = NormalizeProperty(declaration[..colon].Trim());
            var value = declaration[(colon + 1)..].Trim();
            if (value.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
                value = value[..^"!important".Length].Trim();
            if (property.Length == 0 || value.Length == 0) continue;
            result[property] = value;
        }
        return result;
    }

    /// <summary>Comma-splits a shorthand/longhand list without
    /// breaking parenthesised functions (cubic-bezier, steps,
    /// linear all contain commas).</summary>
    internal static List<string> SplitCommaTopLevel(string? source) =>
        string.IsNullOrWhiteSpace(source)
            ? []
            : SplitTopLevel(source, ',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();

    private static IEnumerable<string> SplitTopLevel(string text, char separator)
    {
        int start = 0, depth = 0, i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c is '"' or '\'') { SkipString(text, ref i); continue; }
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (c == separator && depth == 0) { yield return text[start..i]; start = i + 1; }
            i++;
        }
        yield return text[start..];
    }

    private static void SkipString(string text, ref int i)
    {
        char quote = text[i];
        i++;
        while (i < text.Length)
        {
            if (text[i] == '\\') { i += 2; continue; }
            if (text[i] == quote) { i++; return; }
            i++;
        }
    }

    private static void SkipWhitespace(string text, ref int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
    }

    private static int IndexOfInsensitive(string text, string value, int start) =>
        text.IndexOf(value, start, StringComparison.OrdinalIgnoreCase);
}

/// <summary>CSS animation-direction values.</summary>
internal enum AnimationDirection { Normal, Reverse, Alternate, AlternateReverse }

/// <summary>CSS animation-fill-mode values.</summary>
internal enum AnimationFillMode { None, Forwards, Backwards, Both }

/// <summary>Easing: the CSS transition/animation timing-function subset
/// the slice evaluates (keywords, cubic-bezier, steps). linear() easing
/// is not parsed (documented gap).</summary>
internal abstract class TimingFunction
{
    public abstract double Evaluate(double progress);

    public static TimingFunction Identity { get; } = new LinearTiming();

    public static TimingFunction Parse(string? source)
    {
        var text = (source ?? "").Trim().ToLowerInvariant();
        return text switch
        {
            "" or "linear" => Identity,
            "ease" => CubicBezier(0.25, 0.1, 0.25, 1),
            "ease-in" => CubicBezier(0.42, 0, 1, 1),
            "ease-out" => CubicBezier(0, 0, 0.58, 1),
            "ease-in-out" => CubicBezier(0.42, 0, 0.58, 1),
            "step-start" => Steps(1, true),
            "step-end" => Steps(1, false),
            _ when text.StartsWith("cubic-bezier(") && text.EndsWith(')') => ParseCubic(text),
            _ when text.StartsWith("steps(") && text.EndsWith(')') => ParseSteps(text),
            _ when text.StartsWith("linear(") && text.EndsWith(')')
                && TryParseLinearStops(text, out var stops) => LinearStops(stops),
            _ => Identity, // unknown timing: fail open to linear
        };
    }

    private static TimingFunction ParseCubic(string text)
    {
        var args = text["cubic-bezier(".Length..^1].Split(',').Select(a => a.Trim()).ToArray();
        if (args.Length == 4 && args.All(a => double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
        {
            var p = args.Select(a => double.Parse(a, CultureInfo.InvariantCulture)).ToArray();
            if (p[0] >= 0 && p[0] <= 1 && p[2] >= 0 && p[2] <= 1)
                return CubicBezier(p[0], p[1], p[2], p[3]);
        }
        return Identity;
    }

    private static TimingFunction ParseSteps(string text)
    {
        var args = text["steps(".Length..^1].Split(',').Select(a => a.Trim()).ToArray();
        if (args.Length >= 1 && int.TryParse(args[0], out var n) && n > 0)
        {
            var jump = args.Length > 1 ? args[1] : "end";
            return jump switch
            {
                "start" or "jump-start" => Steps(n, StepJump.Start),
                "end" or "jump-end" => Steps(n, StepJump.End),
                "jump-none" => Steps(n, StepJump.None),
                "jump-both" => Steps(n, StepJump.Both),
                _ => Steps(n, false),
            };
        }
        return Identity;
    }

    /// <summary>Strict easing validation for the script surface
    /// (Element.animate, KeyframeEffect, updateTiming): the CSS
    /// shorthand path fails open to linear, but WebIDL rejects an
    /// invalid easing with a TypeError. Returns the function and
    /// its serialised form (Chrome 158 shapes: keywords lowercased,
    /// linear() stops as "value position%").</summary>
    public static bool TryParseEasing(string? source, out TimingFunction fn, out string normalized)
    {
        fn = Identity;
        normalized = "linear";
        var text = (source ?? "").Trim();
        if (text.Length == 0) return true;
        var lower = text.ToLowerInvariant();
        switch (lower)
        {
            case "linear":
            case "ease":
            case "ease-in":
            case "ease-out":
            case "ease-in-out":
            case "step-start":
            case "step-end":
                fn = Parse(lower);
                normalized = lower;
                return true;
        }
        if (lower.StartsWith("cubic-bezier(") && lower.EndsWith(')'))
        {
            var args = lower["cubic-bezier(".Length..^1].Split(',').Select(a => a.Trim()).ToArray();
            if (args.Length == 4 && args.All(a => double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
            {
                var p = args.Select(a => double.Parse(a, CultureInfo.InvariantCulture)).ToArray();
                if (p[0] >= 0 && p[0] <= 1 && p[2] >= 0 && p[2] <= 1
                    && p.All(double.IsFinite))
                {
                    fn = CubicBezier(p[0], p[1], p[2], p[3]);
                    normalized = $"cubic-bezier({p[0]}, {p[1]}, {p[2]}, {p[3]})";
                    return true;
                }
            }
            return false;
        }
        if (lower.StartsWith("steps(") && lower.EndsWith(')'))
        {
            var args = lower["steps(".Length..^1].Split(',').Select(a => a.Trim()).ToArray();
            if (args.Length >= 1 && int.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0)
            {
                var jump = args.Length > 1 ? args[1] : "end";
                StepJump mode = jump switch
                {
                    "start" or "jump-start" => StepJump.Start,
                    "end" or "jump-end" => StepJump.End,
                    "jump-none" => StepJump.None,
                    "jump-both" => StepJump.Both,
                    _ => (StepJump)(-1),
                };
                if ((int)mode >= 0)
                {
                    fn = Steps(n, mode);
                    normalized = $"steps({n}, {jump})";
                    return true;
                }
            }
            return false;
        }
        if (lower.StartsWith("linear(") && lower.EndsWith(')'))
        {
            if (TryParseLinearStops(lower, out var stops))
            {
                fn = LinearStops(stops);
                normalized = "linear(" + string.Join(", ", stops.Select(s =>
                    FormatDouble(s.Value) + " " + FormatDouble(s.Position * 100) + "%")) + ")";
                return true;
            }
            return false;
        }
        return false;
    }

    private static string FormatDouble(double value)
    {
        if (value == Math.Truncate(value) && Math.Abs(value) < 1e15)
            return ((long)value).ToString(CultureInfo.InvariantCulture);
        return value.ToString("G17", CultureInfo.InvariantCulture);
    }

    private static bool TryParseLinearStops(string text, out List<(double Value, double Position)> stops)
    {
        // linear(a, b 25%, ...): at least two stops, each a number
        // with an optional percentage. Unpositioned stops distribute
        // evenly (first 0, last 1); Chrome 158 serialises
        // linear(0, 1) as "linear(0 0%, 1 100%)".
        stops = [];
        var inner = text["linear(".Length..^1];
        var parts = inner.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (parts.Count < 2) return false;
        var values = new List<double>();
        var positions = new List<double?>();
        foreach (var part in parts)
        {
            var tokens = part.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length is < 1 or > 2) return false;
            if (!double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !double.IsFinite(value)) return false;
            double? position = null;
            if (tokens.Length == 2)
            {
                var pos = tokens[1];
                if (!pos.EndsWith('%')) return false;
                if (!double.TryParse(pos[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                    || !double.IsFinite(pct)) return false;
                position = pct / 100;
            }
            values.Add(value);
            positions.Add(position);
        }
        // Distribute unpositioned stops evenly between their positioned
        // neighbours (CSS Easing 2): a run touching the start puts its
        // first stop at 0, a run touching the end puts its last stop at 1
        // (Chrome 158: linear(0, 1) serialises as "linear(0 0%, 1 100%)").
        var resolved = new double[values.Count];
        int i = 0;
        while (i < values.Count)
        {
            if (positions[i] is { } fixed_)
            {
                resolved[i] = fixed_;
                i++;
                continue;
            }
            int run = i;
            while (run < values.Count && positions[run] is null) run++;
            int n = run - i;
            double before = i == 0 ? 0 : resolved[i - 1];
            double after = run >= values.Count ? 1 : positions[run]!.Value;
            for (int k = i; k < run; k++)
            {
                if (i == 0 && run >= values.Count)
                    resolved[k] = n == 1 ? 0 : before + (after - before) * (k - i) / (n - 1);
                else if (i == 0)
                    resolved[k] = after * (k - i) / n;
                else if (run >= values.Count)
                    resolved[k] = before + (after - before) * (k - i + 1) / n;
                else
                    resolved[k] = before + (after - before) * (k - i + 1) / (n + 1);
            }
            i = run;
        }
        for (int k = 0; k < values.Count; k++)
            stops.Add((values[k], resolved[k]));
        return true;
    }

    public static TimingFunction CubicBezier(double x1, double y1, double x2, double y2) =>
        new CubicBezierTiming(x1, y1, x2, y2);

    public static TimingFunction Steps(int count, bool jumpStart) =>
        new StepsTiming(count, jumpStart ? StepJump.Start : StepJump.End);

    public static TimingFunction Steps(int count, StepJump jump) =>
        new StepsTiming(count, jump);

    public static TimingFunction LinearStops(List<(double Value, double Position)> stops) =>
        new LinearStopsTiming(stops);

    private sealed class LinearTiming : TimingFunction
    {
        public override double Evaluate(double progress) => progress;
    }

    private sealed class CubicBezierTiming(double x1, double y1, double x2, double y2) : TimingFunction
    {
        public override double Evaluate(double x)
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            // Solve x(t) = x for t, then return y(t). Newton with a
            // bisection fallback (the curve is monotonic in x for
            // x1,x2 in [0,1]). The tight exit (1e-12) serves the
            // 1e-9 progress pins; each extra round is one cheap
            // polynomial evaluation.
            double t = x;
            for (var k = 0; k < 16; k++)
            {
                double dx = Bezier(t, x1, x2) - x;
                if (Math.Abs(dx) < 1e-12) break;
                double slope = BezierSlope(t, x1, x2);
                if (Math.Abs(slope) < 1e-6) break;
                t = Math.Clamp(t - dx / slope, 0, 1);
            }
            if (Math.Abs(Bezier(t, x1, x2) - x) > 1e-4)
            {
                double lo = 0, hi = 1;
                t = x;
                for (var k = 0; k < 24; k++)
                {
                    t = (lo + hi) / 2;
                    if (Bezier(t, x1, x2) < x) lo = t; else hi = t;
                }
            }
            return Bezier(t, y1, y2);
        }

        private static double Bezier(double t, double p1, double p2)
        {
            double u = 1 - t;
            return 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t;
        }

        private static double BezierSlope(double t, double p1, double p2)
        {
            double u = 1 - t;
            return 3 * u * u * p1 + 6 * u * t * (p2 - p1) + 3 * t * t * (1 - p2);
        }
    }

    /// <summary>steps() jump terms: End and None pace identically
    /// (the change lands at the interval end); Start jumps at the
    /// beginning; Both jumps at both ends.</summary>
    internal enum StepJump { Start, End, None, Both }

    private sealed class StepsTiming(int count, StepJump jump) : TimingFunction
    {
        public override double Evaluate(double x)
        {
            if (jump == StepJump.Both)
            {
                if (x <= 0) return 1.0 / (count + 1);
                if (x >= 1) return 1;
                return (Math.Floor(x * count) + 1) / (count + 1);
            }
            if (x <= 0) return jump == StepJump.Start ? 1.0 / count : 0;
            if (x >= 1) return 1;
            return jump == StepJump.Start
                ? Math.Min(1, (Math.Floor(x * count) + 1) / count)
                : Math.Floor(x * count) / count;
        }
    }

    private sealed class LinearStopsTiming(List<(double Value, double Position)> stops) : TimingFunction
    {
        public override double Evaluate(double x)
        {
            if (stops.Count == 0) return x;
            if (x <= stops[0].Position) return stops[0].Value;
            for (int i = 1; i < stops.Count; i++)
            {
                if (x <= stops[i].Position)
                {
                    var (v0, p0) = stops[i - 1];
                    var (v1, p1) = stops[i];
                    if (p1 <= p0) return v1;
                    return v0 + (v1 - v0) * (x - p0) / (p1 - p0);
                }
            }
            return stops[^1].Value;
        }
    }
}

/// <summary>Clock-free helpers for CSS time values.</summary>
internal static class CssTime
{
    public static bool TryParse(string? source, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        var text = (source ?? "").Trim().ToLowerInvariant();
        if (text.EndsWith("ms") && double.TryParse(text[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms))
        { value = TimeSpan.FromMilliseconds(ms); return true; }
        if (text.EndsWith('s') && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
        { value = TimeSpan.FromSeconds(s); return true; }
        return false;
    }
}

/// <summary>One item of an element's animation list: the resolved
/// longhands for one comma-separated entry.</summary>
internal sealed record AnimationSpec(
    string Name,
    TimeSpan Duration,
    TimeSpan Delay,
    double Iterations,
    AnimationDirection Direction,
    AnimationFillMode Fill,
    TimingFunction Timing,
    bool Paused,
    TimeSpan EndDelay,
    double IterationStart,
    string EasingText)
{
    public static readonly AnimationSpec Default = new("none", TimeSpan.Zero, TimeSpan.Zero,
        1, AnimationDirection.Normal, AnimationFillMode.None, TimingFunction.Identity, false,
        TimeSpan.Zero, 0, "linear");
}

/// <summary>Parses the animation shorthand and longhands out of a
/// computed style. The cascade never expands shorthands in this slice,
/// so both live side by side: when a longhand is present it wins over
/// the shorthand (a documented approximation — the cascade's source
/// order between them is not visible here). Comma lists of differing
/// lengths cycle the shorter ones, per CSS.</summary>
internal static class AnimationSpecParser
{
    public static List<AnimationSpec> Parse(IReadOnlyDictionary<string, string> style)
    {
        var names = SplitList(style.TryGetValue("animation-name", out var n) ? n : null);
        List<AnimationSpec> items;
        if (names.Count > 0)
            items = names.Select(name => AnimationSpec.Default with { Name = name.Trim() }).ToList();
        else if (style.TryGetValue("animation", out var shorthand))
            items = KeyframesParser.SplitCommaTopLevel(shorthand).Select(ParseShorthandItem).ToList();
        else
            return [];
        if (items.Count == 0) return [];
        // Longhands overlay the shorthand per item (cycling shorter
        // lists); a longhand kind that is absent leaves the shorthand
        // value alone.
        var durations = ParseTimes(style, "animation-duration", TimeSpan.Zero);
        var delays = ParseTimes(style, "animation-delay", TimeSpan.Zero);
        var iterations = ParseIterations(style);
        var directions = ParseKeywords(style, "animation-direction",
            t => t switch
            {
                "reverse" => AnimationDirection.Reverse,
                "alternate" => AnimationDirection.Alternate,
                "alternate-reverse" => AnimationDirection.AlternateReverse,
                _ => AnimationDirection.Normal,
            });
        var fills = ParseKeywords(style, "animation-fill-mode",
            t => t switch
            {
                "forwards" => AnimationFillMode.Forwards,
                "backwards" => AnimationFillMode.Backwards,
                "both" => AnimationFillMode.Both,
                _ => AnimationFillMode.None,
            });
        var timingTexts = SplitList(style.TryGetValue("animation-timing-function", out var tf) ? tf : null);
        var timings = timingTexts.Select(TimingFunction.Parse).ToList();
        var timingNames = timingTexts.Select(NormalizeEasingText).ToList();
        var pausedFlags = ParseKeywords(style, "animation-play-state", t => t == "paused");
        return items.Select((item, index) => item with
        {
            Duration = durations.Count == 0 ? item.Duration : Cycle(durations, index, TimeSpan.Zero),
            Delay = delays.Count == 0 ? item.Delay : Cycle(delays, index, TimeSpan.Zero),
            Iterations = iterations.Count == 0 ? item.Iterations : Cycle(iterations, index, 1),
            Direction = directions.Count == 0 ? item.Direction : Cycle(directions, index, AnimationDirection.Normal),
            Fill = fills.Count == 0 ? item.Fill : Cycle(fills, index, AnimationFillMode.None),
            Timing = timings.Count == 0 ? item.Timing : Cycle(timings, index, TimingFunction.Identity),
            EasingText = timingNames.Count == 0 ? item.EasingText : Cycle(timingNames, index, "linear"),
            Paused = pausedFlags.Count == 0 ? item.Paused : Cycle(pausedFlags, index, false),
        }).ToList();
    }

    private static AnimationSpec ParseShorthandItem(string text)
    {
        var spec = AnimationSpec.Default;
        string? name = null, timing = null;
        TimeSpan duration = TimeSpan.Zero, delay = TimeSpan.Zero;
        double iterations = 1;
        var direction = AnimationDirection.Normal;
        var fill = AnimationFillMode.None;
        bool paused = false, nameSet = false, timingSet = false;
        bool seenTime = false;
        foreach (var token in Tokenize(text))
        {
            var lower = token.ToLowerInvariant();
            if (CssTime.TryParse(lower, out var time))
            {
                // The first time sets the duration, the second the delay.
                if (!seenTime) { duration = time; seenTime = true; }
                else delay = time;
                continue;
            }
            if (!timingSet && IsTimingKeyword(lower)) { timing = token; timingSet = true; continue; }
            switch (lower)
            {
                case "infinite": iterations = double.PositiveInfinity; break;
                case "normal": break; // normal is both a direction and (default) fill keyword
                case "reverse": direction = AnimationDirection.Reverse; break;
                case "alternate": direction = AnimationDirection.Alternate; break;
                case "alternate-reverse": direction = AnimationDirection.AlternateReverse; break;
                case "none" when !nameSet: name = "none"; nameSet = true; break;
                case "none": break;
                case "forwards": fill = AnimationFillMode.Forwards; break;
                case "backwards": fill = AnimationFillMode.Backwards; break;
                case "both": fill = AnimationFillMode.Both; break;
                case "running": paused = false; break;
                case "paused": paused = true; break;
                default:
                    if (double.TryParse(lower, NumberStyles.Float, CultureInfo.InvariantCulture, out var count) && count >= 0)
                    { iterations = count; break; }
                    if (!nameSet) { name = token; nameSet = true; }
                    break;
            }
        }
        return spec with
        {
            Name = name ?? "none",
            Duration = duration,
            Delay = delay,
            Iterations = iterations,
            Direction = direction,
            Fill = fill,
            Timing = timing is null ? TimingFunction.Identity : TimingFunction.Parse(timing),
            EasingText = timing is null ? "linear" : NormalizeEasingText(timing),
            Paused = paused,
        };
    }

    /// <summary>Canonical serialised easing text (keywords
    /// lowercased, functions canonicalised); unparsable text
    /// fails open to "linear", matching TimingFunction.Parse.</summary>
    internal static string NormalizeEasingText(string? source) =>
        TimingFunction.TryParseEasing(source, out _, out var normalized) ? normalized : "linear";

    private static List<string> Tokenize(string text)
    {
        // Functions (cubic-bezier(...), steps(...)) contain commas and
        // spaces; keep each parenthesized group as one token.
        var tokens = new List<string>();
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) break;
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                if (text[i] == '(')
                {
                    int depth = 0;
                    while (i < text.Length)
                    {
                        if (text[i] == '(') depth++;
                        else if (text[i] == ')') { depth--; i++; break; }
                        i++;
                    }
                    break;
                }
                i++;
            }
            if (i > start) tokens.Add(text[start..i]);
        }
        return tokens;
    }

    private static bool IsTimingKeyword(string lower) =>
        lower is "linear" or "ease" or "ease-in" or "ease-out" or "ease-in-out"
            or "step-start" or "step-end"
            || lower.StartsWith("cubic-bezier(") || lower.StartsWith("steps(") || lower.StartsWith("linear(");

    private static List<string> SplitList(string? source) => KeyframesParser.SplitCommaTopLevel(source);

    private static List<TimeSpan> ParseTimes(IReadOnlyDictionary<string, string> style, string property, TimeSpan fallback)
    {
        if (!style.TryGetValue(property, out var raw)) return [];
        var parsed = new List<TimeSpan>();
        foreach (var part in SplitList(raw))
            parsed.Add(CssTime.TryParse(part, out var time) ? time : fallback);
        return parsed;
    }

    private static List<double> ParseIterations(IReadOnlyDictionary<string, string> style)
    {
        if (!style.TryGetValue("animation-iteration-count", out var raw)) return [];
        var parsed = new List<double>();
        foreach (var part in SplitList(raw))
        {
            if (part.Equals("infinite", StringComparison.OrdinalIgnoreCase)) parsed.Add(double.PositiveInfinity);
            else if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var count) && count >= 0) parsed.Add(count);
        }
        return parsed;
    }

    private static List<T> ParseKeywords<T>(IReadOnlyDictionary<string, string> style, string property, Func<string, T> map)
    {
        if (!style.TryGetValue(property, out var raw)) return [];
        return SplitList(raw).Select(p => map(p.ToLowerInvariant())).ToList();
    }

    private static T Cycle<T>(List<T> list, int index, T fallback) =>
        list.Count == 0 ? fallback : list[index % list.Count];
}

/// <summary>One item of an element's transition list.</summary>
internal sealed record TransitionSpec(
    string Property,
    TimeSpan Duration,
    TimeSpan Delay,
    TimingFunction Timing)
{
    public bool Matches(string property, bool animatable) =>
        Property == "all" ? animatable
        : string.Equals(Property, property, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Parses the transition shorthand and longhands (same
/// longhand-wins approximation and list-cycling as animations).</summary>
internal static class TransitionSpecParser
{
    public static List<TransitionSpec> Parse(IReadOnlyDictionary<string, string> style)
    {
        var properties = SplitList(style.TryGetValue("transition-property", out var p) ? p : null);
        List<TransitionSpec> items;
        if (properties.Count > 0)
            items = properties.Select(property => new TransitionSpec(property.Trim(), TimeSpan.Zero, TimeSpan.Zero, TimingFunction.Identity)).ToList();
        else if (style.TryGetValue("transition", out var shorthand))
            items = KeyframesParser.SplitCommaTopLevel(shorthand).Select(ParseShorthandItem).ToList();
        else
            return [];
        if (items.Count == 0) return [];
        var durations = ParseTimes(style, "transition-duration");
        var delays = ParseTimes(style, "transition-delay");
        var timings = SplitList(style.TryGetValue("transition-timing-function", out var tf) ? tf : null)
            .Select(TimingFunction.Parse).ToList();
        return items.Select((item, index) => item with
        {
            Duration = durations.Count == 0 ? item.Duration : Cycle(durations, index, TimeSpan.Zero),
            Delay = delays.Count == 0 ? item.Delay : Cycle(delays, index, TimeSpan.Zero),
            Timing = timings.Count == 0 ? item.Timing : Cycle(timings, index, TimingFunction.Identity),
        }).ToList();
    }

    private static TransitionSpec ParseShorthandItem(string text)
    {
        string property = "all";
        var duration = TimeSpan.Zero;
        var delay = TimeSpan.Zero;
        TimingFunction timing = TimingFunction.Identity;
        bool hasDuration = false, propertySet = false, timingSet = false;
        foreach (var token in text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var lower = token.ToLowerInvariant();
            if (CssTime.TryParse(lower, out var time))
            {
                if (!hasDuration) { duration = time; hasDuration = true; }
                else delay = time;
                continue;
            }
            if (!timingSet && IsTimingKeyword(lower, token)) { timing = TimingFunction.Parse(token); timingSet = true; continue; }
            if (!propertySet) { property = token; propertySet = true; }
        }
        return new(property, duration, delay, timing);
    }

    private static bool IsTimingKeyword(string lower, string raw) =>
        lower is "linear" or "ease" or "ease-in" or "ease-out" or "ease-in-out"
            or "step-start" or "step-end"
            || lower.StartsWith("cubic-bezier(") || lower.StartsWith("steps(") || lower.StartsWith("linear(");

    private static List<string> SplitList(string? source) => KeyframesParser.SplitCommaTopLevel(source);

    private static List<TimeSpan> ParseTimes(IReadOnlyDictionary<string, string> style, string property)
    {
        if (!style.TryGetValue(property, out var raw)) return [];
        var parsed = new List<TimeSpan>();
        foreach (var part in SplitList(raw))
            if (CssTime.TryParse(part, out var time)) parsed.Add(time);
        return parsed;
    }

    private static T Cycle<T>(List<T> list, int index, T fallback) =>
        list.Count == 0 ? fallback : list[index % list.Count];
}

/// <summary>The sampled position of an animation at one local time:
/// which phase it is in and, when it has an effect, the eased
/// iteration progress in [0,1] (easing may overshoot; interpolation
/// extrapolates naturally).</summary>
internal enum AnimationPhase { Before, Active, After, None }

internal readonly record struct AnimationSample(AnimationPhase Phase, double Progress);

/// <summary>The Web Animations timing subset CSS animations use:
/// delay shift, finite/infinite iteration, per-iteration direction,
/// fill-modes, zero-duration handling. Pure function of (spec,
/// localTime): no clock.</summary>
internal static class AnimationClock
{
    public static AnimationSample Sample(AnimationSpec spec, TimeSpan localTime)
    {
        double duration = spec.Duration.TotalSeconds;
        if (duration < 0) duration = 0;
        double delay = spec.Delay.TotalSeconds;
        double iterations = spec.Iterations;
        if (iterations < 0) iterations = 0;
        double endDelay = spec.EndDelay.TotalSeconds;
        if (endDelay < 0) endDelay = 0;
        double shift = spec.IterationStart;
        if (!(shift >= 0)) shift = 0;
        double activeDuration = duration * iterations; // 0 * Infinity = NaN: handled below
        if (double.IsNaN(activeDuration)) activeDuration = 0;
        double end = delay + activeDuration + endDelay;
        double t = localTime.TotalSeconds;

        // Zero-duration (or zero-iteration) animations have no active
        // phase: before the delay point they show the backwards fill,
        // at/after it the forwards fill (the end delay is part of
        // the after phase).
        if (duration <= 0 || iterations <= 0 || double.IsInfinity(iterations) && duration <= 0)
        {
            if (t < delay) return FillSample(spec, backwards: true);
            return FillSample(spec, backwards: false);
        }
        if (t < delay) return FillSample(spec, backwards: true);
        if (!double.IsPositiveInfinity(activeDuration) && t >= end) return FillSample(spec, backwards: false);

        // iterationStart shifts which iteration the local time lands
        // in: the shifted position drives both the iteration index
        // (and hence the direction) and the within-iteration
        // progress. Chrome 158 pin: duration 1000, iterationStart
        // 0.5, local 250 -> progress 0.75, iteration 0.
        double shifted = duration > 0 ? (t - delay) / duration + shift : shift;
        double iteration = Math.Floor(shifted);
        if (!double.IsPositiveInfinity(iterations) && (t - delay) / duration >= iterations)
            return FillSample(spec, backwards: false);
        double iterationTime = Math.Clamp(shifted - iteration, 0, 1);
        bool reversed = IsReversed(spec.Direction, (long)iteration);
        double progress = reversed ? 1 - iterationTime : iterationTime;
        return new(AnimationPhase.Active, spec.Timing.Evaluate(progress));
    }

    private static AnimationSample FillSample(AnimationSpec spec, bool backwards)
    {
        var fill = spec.Fill;
        bool applies = backwards
            ? fill is AnimationFillMode.Backwards or AnimationFillMode.Both
            : fill is AnimationFillMode.Forwards or AnimationFillMode.Both;
        if (!applies) return new(AnimationPhase.None, 0);
        // The fill position follows iteration 0's direction backwards
        // and the last iteration's direction forwards: a normal
        // animation holds progress 0 before it starts and 1 after it
        // ends; a reversed one holds 1 before and 0 after.
        bool reversed = backwards
            ? spec.Direction is AnimationDirection.Reverse or AnimationDirection.AlternateReverse
            : EndReversed(spec);
        double progress = backwards ? (reversed ? 1 : 0) : (reversed ? 0 : 1);
        return new(backwards ? AnimationPhase.Before : AnimationPhase.After, progress);
    }

    private static bool EndReversed(AnimationSpec spec)
    {
        if (double.IsPositiveInfinity(spec.Iterations)) return false; // no after phase
        if (spec.Iterations <= 0) return false;
        long last = Math.Max(0, (long)Math.Ceiling(spec.Iterations) - 1);
        return IsReversed(spec.Direction, last);
    }

    private static bool IsReversed(AnimationDirection direction, long iteration) => direction switch
    {
        AnimationDirection.Reverse => true,
        AnimationDirection.Alternate => iteration % 2 == 1,
        AnimationDirection.AlternateReverse => iteration % 2 == 0,
        _ => false,
    };
}

/// <summary>Interpolates one animated property between two keyframe
/// values. Lengths lerp in specified units when both sides agree
/// (px, %, em...), else resolve to pixels when the machinery allows;
/// colors lerp in sRGB; opacity and plain numbers lerp; transforms
/// lerp per function when both lists agree in shape; anything else is
/// a discrete flip at 50% progress. Returns null when neither side
/// parses (the declaration is left alone).</summary>
internal static class ValueInterpolator
{
    private static readonly HashSet<string> LengthProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "width", "height", "min-width", "min-height", "max-width", "max-height",
        "left", "right", "top", "bottom",
        "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding-top", "padding-right", "padding-bottom", "padding-left",
        "font-size", "text-indent", "line-height",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
        "outline-width", "flex-basis", "column-gap", "row-gap", "gap",
    };

    private static readonly HashSet<string> NumberProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "opacity", "flex-grow", "flex-shrink", "z-index", "line-height",
    };

    private static readonly HashSet<string> ColorProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "color", "background-color",
        "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "outline-color", "text-decoration-color",
    };

    public static bool IsAnimatable(string property) =>
        LengthProperties.Contains(property) || NumberProperties.Contains(property)
        || ColorProperties.Contains(property)
        || string.Equals(property, "transform", StringComparison.OrdinalIgnoreCase)
        || string.Equals(property, "visibility", StringComparison.OrdinalIgnoreCase);

    /// <summary>Expands the keyframe shorthands the slice understands
    /// (background with a bare color) to their longhand.</summary>
    public static KeyValuePair<string, string>? ExpandShorthand(string property, string value)
    {
        if (string.Equals(property, "background", StringComparison.OrdinalIgnoreCase)
            && CssColor.TryParse(value.Trim(), out _))
            return new("background-color", value.Trim());
        return null;
    }

    public static string? Interpolate(string property, string from, string to, double progress)
    {
        if (string.Equals(from.Trim(), to.Trim(), StringComparison.Ordinal)) return from.Trim();
        if (string.Equals(property, "transform", StringComparison.OrdinalIgnoreCase))
            return InterpolateTransform(from, to, progress);
        if (string.Equals(property, "visibility", StringComparison.OrdinalIgnoreCase))
            return progress < 0.5 ? from.Trim() : to.Trim();
        if (ColorProperties.Contains(property))
            return InterpolateColor(from, to, progress);
        if (LengthProperties.Contains(property))
            return InterpolateLength(from, to, progress) ?? Discrete(from, to, progress);
        if (NumberProperties.Contains(property))
            return InterpolateNumber(from, to, progress) ?? Discrete(from, to, progress);
        return Discrete(from, to, progress);
    }

    public static string Discrete(string from, string to, double progress) =>
        progress < 0.5 ? from.Trim() : to.Trim();

    /// <summary>Additive (and accumulative -- the sampler treats
    /// them identically within one iteration, matching all seven
    /// Chrome 158 probes) composition of an effect value onto its
    /// underlying value. Numbers, same-unit lengths and colors add
    /// channel-wise; anything else (transforms, mixed units,
    /// unparsable pairs) returns null and the caller falls back to
    /// replace -- a named gap, not a silent coercion.</summary>
    internal static string? AddValues(string property, string underlying, string value)
    {
        var u = underlying.Trim();
        var v = value.Trim();
        if (ColorProperties.Contains(property))
        {
            if (!CssColor.TryParse(u, out var a) || !CssColor.TryParse(v, out var b)) return null;
            double r = Clamp01(a.R + b.R);
            double g = Clamp01(a.G + b.G);
            double bl = Clamp01(a.B + b.B);
            double al = Clamp01(a.A + b.A);
            return $"rgba({(int)Math.Round(r * 255)}, {(int)Math.Round(g * 255)}, {(int)Math.Round(bl * 255)}, {FormatNumber(al)})";
        }
        if (LengthProperties.Contains(property))
        {
            if (SameUnit(u, v, out var unit, out var na, out var nb))
                return FormatNumber(na + nb) + unit;
            return null;
        }
        if (double.TryParse(u, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            return FormatNumber(x + y);
        return null;
    }

    private static string? InterpolateNumber(string from, string to, double progress)
    {
        if (!double.TryParse(from.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) return null;
        if (!double.TryParse(to.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) return null;
        return FormatNumber(a + (b - a) * progress);
    }

    private static string? InterpolateLength(string from, string to, double progress)
    {
        var a = from.Trim();
        var b = to.Trim();
        // Same-unit fast path: lerp the numbers, keep the unit (covers
        // px, %, em... without needing a layout context).
        if (SameUnit(a, b, out var unit, out var na, out var nb))
            return FormatNumber(na + (nb - na) * progress) + unit;
        // Mixed units: resolve both to pixels against a font/viewport
        // context (percentages without a base stay discrete).
        if (CssCalc.TryParse(a, out var ca) && CssCalc.TryParse(b, out var cb))
        {
            var context = new CssLengthContext(16, 16, null, 1024, 768);
            var ra = ca.ResolveLength(context);
            var rb = cb.ResolveLength(context);
            if (ra is { } xa && rb is { } xb)
                return FormatNumber(xa + (xb - xa) * progress) + "px";
        }
        return null;
    }

    private static bool SameUnit(string a, string b, out string unit, out double na, out double nb)
    {
        unit = "";
        na = nb = 0;
        return SplitUnit(a, out var ua, out na) && SplitUnit(b, out var ub, out nb)
            && string.Equals(ua, ub, StringComparison.OrdinalIgnoreCase)
            && ((unit = ua) is not null);
    }

    private static bool SplitUnit(string text, out string unit, out double number)
    {
        unit = "";
        number = 0;
        var t = text.Trim();
        if (t.EndsWith('%'))
        {
            unit = "%";
            return double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }
        int k = t.Length;
        while (k > 0 && char.IsLetter(t[k - 1])) k--;
        if (k == t.Length)
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        unit = t[k..].ToLowerInvariant();
        return double.TryParse(t[..k], NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }

    private static string? InterpolateColor(string from, string to, double progress)
    {
        if (!CssColor.TryParse(from.Trim(), out var a)) return null;
        if (!CssColor.TryParse(to.Trim(), out var b)) return null;
        double r = Clamp01(a.R + (b.R - a.R) * progress);
        double g = Clamp01(a.G + (b.G - a.G) * progress);
        double bl = Clamp01(a.B + (b.B - a.B) * progress);
        double al = Clamp01(a.A + (b.A - a.A) * progress);
        return $"rgba({(int)Math.Round(r * 255)}, {(int)Math.Round(g * 255)}, {(int)Math.Round(bl * 255)}, {FormatNumber(al)})";
    }

    private static double Clamp01(double v) => Math.Clamp(v, 0, 1);

    // ---- transforms: same-shape function-list lerp ------------------

    internal sealed record TransformStep(string Name, double[] Args, string[] Units, bool[] IsAngle);

    /// <summary>The identity transform in the shape of a transform
    /// value: the same functions with zero arguments (unitless
    /// zeros adopt the other side's units inside
    /// InterpolateTransform). Lets a "none" endpoint ramp instead
    /// of going discrete: a missing 0% or 100% keyframe synthesizes
    /// from the underlying value, which for transform is "none".
    /// Returns "none" when the shape does not parse.</summary>
    internal static string TransformIdentityFor(string other)
    {
        if (!TryParseTransform(other, out var steps) || steps.Count == 0) return "none";
        return string.Join(" ", steps.Select(static s =>
            $"{s.Name}({string.Join(", ", Enumerable.Repeat("0", s.Args.Length))})"));
    }

    private static string? InterpolateTransform(string from, string to, double progress)
    {
        if (!TryParseTransform(from, out var a) || !TryParseTransform(to, out var b)) return null;
        if (a.Count != b.Count) return Discrete(from, to, progress);
        var parts = new List<string>();
        for (var k = 0; k < a.Count; k++)
        {
            var x = a[k];
            var y = b[k];
            if (!string.Equals(x.Name, y.Name, StringComparison.Ordinal) || x.Args.Length != y.Args.Length)
                return Discrete(from, to, progress);
            var args = new string[x.Args.Length];
            for (var j = 0; j < x.Args.Length; j++)
            {
                if (x.IsAngle[j] != y.IsAngle[j]) return Discrete(from, to, progress);
                // A unitless zero adopts the other side's unit.
                bool xZero = x.Units[j].Length == 0 && x.Args[j] == 0;
                bool yZero = y.Units[j].Length == 0 && y.Args[j] == 0;
                string unit = x.Units[j].Length > 0 ? x.Units[j] : y.Units[j];
                if (!string.Equals(x.Units[j], y.Units[j], StringComparison.OrdinalIgnoreCase) && !xZero && !yZero)
                    return Discrete(from, to, progress);
                args[j] = FormatNumber(x.Args[j] + (y.Args[j] - x.Args[j]) * progress) + unit;
            }
            parts.Add($"{x.Name}({string.Join(", ", args)})");
        }
        return string.Join(" ", parts);
    }

    internal static bool TryParseTransform(string source, out List<TransformStep> steps)
    {
        steps = [];
        int i = 0;
        while (i < source.Length)
        {
            while (i < source.Length && char.IsWhiteSpace(source[i])) i++;
            if (i >= source.Length) break;
            int nameStart = i;
            while (i < source.Length && (char.IsLetter(source[i]) || char.IsDigit(source[i]) || source[i] == '-')) i++;
            if (i >= source.Length || source[i] != '(' || i == nameStart) return false;
            var name = source[nameStart..i].ToLowerInvariant();
            i++;
            int depth = 1, argStart = i;
            while (i < source.Length && depth > 0)
            {
                if (source[i] == '(') depth++;
                else if (source[i] == ')') depth--;
                i++;
            }
            if (depth != 0) return false;
            var args = source[argStart..(i - 1)].Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!BuildStep(name, args, out var step)) return false;
            steps.Add(step);
        }
        return steps.Count > 0;
    }

    private static bool BuildStep(string name, string[] args, out TransformStep step)
    {
        step = null!;
        bool Length(string token, out double value, out string unit)
        {
            value = 0; unit = "";
            var t = token.Trim();
            if (t.EndsWith('%') && double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
            { value = pct; unit = "%"; return true; }
            // Plain lengths keep their specified unit for emission; a
            // unitless zero matches any unit at interpolation time
            // (calc() expressions stay discrete — a documented gap).
            if (!SplitUnit(t, out unit, out value)) return false;
            return unit.Length > 0 || value == 0;
        }
        bool Number(string token, out double value) =>
            double.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        bool Angle(string token, out double degrees)
        {
            degrees = 0;
            var t = token.Trim().ToLowerInvariant();
            (string Suffix, double Factor)[] units = [("deg", 1), ("grad", 0.9), ("rad", 180 / Math.PI), ("turn", 360)];
            foreach (var (suffix, factor) in units)
                if (t.EndsWith(suffix, StringComparison.Ordinal)
                    && double.TryParse(t[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                { degrees = v * factor; return true; }
            return false;
        }
        double[] plain = new double[Math.Max(args.Length, 2)];
        switch (name)
        {
            case "translate":
                if (args.Length == 1) return TranslatePair(args[0], "0", out step);
                if (args.Length == 2) return TranslatePair(args[0], args[1], out step);
                return false;
            case "translatex":
                if (args.Length != 1) return false;
                return TranslatePair(args[0], "0", out step, single: "translatex");
            case "translatey":
                if (args.Length != 1) return false;
                return TranslatePair("0", args[0], out step, single: "translatey");
            case "scale":
                if (args.Length is not (1 or 2)) return false;
                if (!Number(args[0], out plain[0])) return false;
                plain[1] = args.Length == 2 ? (Number(args[1], out var s2) ? s2 : double.NaN) : plain[0];
                if (double.IsNaN(plain[1])) return false;
                step = new(name, [.. plain[..2]], ["", ""], [false, false]);
                return true;
            case "scalex" or "scaley":
                if (args.Length != 1 || !Number(args[0], out plain[0])) return false;
                step = new(name, [plain[0]], [""], [false]);
                return true;
            case "rotate":
                if (args.Length != 1 || !Angle(args[0], out plain[0])) return false;
                step = new(name, [plain[0]], ["deg"], [true]);
                return true;
            case "skewx" or "skewy":
                if (args.Length != 1 || !Angle(args[0], out plain[0])) return false;
                step = new(name, [plain[0]], ["deg"], [true]);
                return true;
            case "skew":
                if (args.Length is not (1 or 2)) return false;
                if (!Angle(args[0], out plain[0])) return false;
                plain[1] = args.Length == 2 ? 0 : 0;
                if (args.Length == 2 && !Angle(args[1], out plain[1])) return false;
                step = new(name, [.. plain[..2]], ["deg", "deg"], [true, true]);
                return true;
            case "matrix":
                if (args.Length != 6) return false;
                for (var k = 0; k < 6; k++) if (!Number(args[k], out plain[k])) return false;
                step = new(name, [.. plain], ["", "", "", "", "", ""], [false, false, false, false, false, false]);
                return true;
            default:
                return false;
        }

        bool TranslatePair(string txText, string tyText, out TransformStep result, string? single = null)
        {
            result = null!;
            if (!Length(txText, out var tx, out var ux)) return false;
            if (!Length(tyText, out var ty, out var uy)) return false;
            result = single switch
            {
                "translatex" => new("translatex", [tx], [ux], [false]),
                "translatey" => new("translatey", [ty], [uy], [false]),
                _ => new("translate", [tx, ty], [ux, uy], [false, false]),
            };
            return true;
        }
    }

    internal static string FormatNumber(double value)
    {
        if (Math.Abs(value) < 0.0000005) value = 0;
        return value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}

/// <summary>One script-authored keyframe before offset resolution:
/// the offset may be null (computed later), declarations are raw
/// property to raw value, easing/composite are the validated
/// serialised forms ("linear", "auto" defaults).</summary>
internal sealed record UnresolvedScriptKeyframe(
    double? Offset,
    Dictionary<string, string> Declarations,
    string Easing,
    string Composite);

/// <summary>A script keyframe with its computed offset and parsed
/// easing, ready to sample. Each stop carries its validated
/// composite ("auto" reads the effect's at sample time); the
/// composite sampler (item 3) composites each endpoint onto the
/// underlying value before interpolating.</summary>
internal sealed record ResolvedScriptKeyframe(
    double Offset,
    double? SpecifiedOffset,
    Dictionary<string, string> Declarations,
    TimingFunction Easing,
    string EasingText,
    string Composite);

/// <summary>Keyframe offset resolution and per-segment sampling
/// for script effects. Resolution order pins the Chrome 158
/// readings: a trailing null offset computes to 1 (a lone
/// keyframe reads computedOffset 1), then a leading null to 0,
/// then the gaps distribute evenly.</summary>
internal static class ScriptKeyframeSampling
{
    public static List<ResolvedScriptKeyframe> Resolve(IList<UnresolvedScriptKeyframe> keyframes)
    {
        var result = new List<ResolvedScriptKeyframe>(keyframes.Count);
        if (keyframes.Count == 0) return result;
        var offsets = new double[keyframes.Count];
        bool[] has = new bool[keyframes.Count];
        for (int i = 0; i < keyframes.Count; i++)
            if (keyframes[i].Offset is { } o && !double.IsNaN(o))
            {
                offsets[i] = Math.Clamp(o, 0, 1);
                has[i] = true;
            }
        // Trailing nulls compute to 1 first (so a lone null reads
        // 1, not 0), then a leading null to 0, then gaps spread.
        if (!has[^1]) { offsets[^1] = 1; has[^1] = true; }
        if (!has[0]) { offsets[0] = 0; has[0] = true; }
        int i2 = 0;
        while (i2 < offsets.Length)
        {
            if (has[i2]) { i2++; continue; }
            int run = i2;
            while (run < offsets.Length && !has[run]) run++;
            double after = run >= offsets.Length ? 1 : offsets[run];
            double before = offsets[i2 - 1];
            for (int k = i2; k < run; k++)
                offsets[k] = before + (after - before) * (k - i2 + 1) / (run - i2 + 1);
            i2 = run;
        }
        for (int i = 0; i < keyframes.Count; i++)
        {
            var kf = keyframes[i];
            TimingFunction ease = kf.Easing == "linear" ? TimingFunction.Identity
                : TimingFunction.TryParseEasing(kf.Easing, out var fn, out _) ? fn : TimingFunction.Identity;
            result.Add(new(offsets[i], kf.Offset, kf.Declarations, ease, kf.Easing, kf.Composite));
        }
        return result;
    }

    /// <summary>Samples resolved script keyframes at an eased
    /// whole-effect progress. Segment pacing comes from the lower
    /// keyframe's easing (the interval starting at it); properties
    /// a stop omits hold their neighbour's value, the same
    /// underlying-value simplification the CSS sampler uses.
    /// Replace-only sampling (no underlying to composite onto).</summary>
    public static Dictionary<string, string> Sample(IList<ResolvedScriptKeyframe> stops, double progress) =>
        Sample(stops, progress, "replace", _ => null);

    /// <summary>Composite sampling (Chrome 158): each endpoint is
    /// composited against the underlying value with its own
    /// composite (`auto` reads the effect's), then the composited
    /// endpoints interpolate. Uniform intervals reduce to
    /// interpolate-then-add by linearity; mixed ones composite
    /// per endpoint (measured: replace/add endpoints lerp 0 and
    /// underlying+1). `iterationComposite: accumulate` shows no
    /// compounding in Chrome 158 (seven probes: flat), so
    /// iterations do not compound here -- documented divergence.</summary>
    public static Dictionary<string, string> Sample(
        IList<ResolvedScriptKeyframe> stops, double progress, string effectComposite, Func<string, string?> underlying)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (stops.Count == 0) return result;
        if (stops.Count == 1)
        {
            foreach (var (property, value) in stops[0].Declarations)
                if (ValueInterpolator.IsAnimatable(property)) result[property] = value;
            return result;
        }
        var properties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stop in stops)
            foreach (var (property, value) in stop.Declarations)
            {
                var expanded = ValueInterpolator.ExpandShorthand(property, value);
                properties.Add(expanded?.Key ?? property);
            }
        foreach (var property in properties)
        {
            if (!ValueInterpolator.IsAnimatable(property)) continue;
            (int Index, string Raw, string Composite)? lower = null, upper = null;
            for (int i = 0; i < stops.Count; i++)
                if (stops[i].Declarations.TryGetValue(property, out var raw))
                {
                    var composite = stops[i].Composite == "auto" ? effectComposite : stops[i].Composite;
                    if (stops[i].Offset <= progress) lower = (i, raw, composite);
                    if (stops[i].Offset >= progress && upper is null) upper = (i, raw, composite);
                }
            var under = underlying(property);
            string? value = (lower, upper) switch
            {
                (null, null) => null,
                ({ } lo, null) => CompositeOne(lo.Composite, under, property, lo.Raw),
                (null, { } hi) => CompositeOne(hi.Composite, under, property, hi.Raw),
                ({ } lo, { } hi) when lo.Index == hi.Index => CompositeOne(hi.Composite, under, property, hi.Raw),
                ({ } lo, { } hi) when stops[hi.Index].Offset == stops[lo.Index].Offset
                    => CompositeOne(hi.Composite, under, property, hi.Raw),
                ({ } lo, { } hi) => ValueInterpolator.Interpolate(property,
                    CompositeOne(lo.Composite, under, property, lo.Raw),
                    CompositeOne(hi.Composite, under, property, hi.Raw),
                    stops[lo.Index].Easing.Evaluate(
                        (progress - stops[lo.Index].Offset) / (stops[hi.Index].Offset - stops[lo.Index].Offset))),
            };
            if (value is not null) result[property] = value;
        }
        return result;
    }

    private static string CompositeOne(string composite, string? under, string property, string raw) =>
        (composite == "add" || composite == "accumulate") && under is not null
        && ValueInterpolator.AddValues(property, under, raw) is { } sum ? sum : raw;
}

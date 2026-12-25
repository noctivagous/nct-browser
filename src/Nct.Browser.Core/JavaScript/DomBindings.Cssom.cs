using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nct.Layout.Browser;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{

    // ---- Constructable stylesheets (Stage 3 CSSOM lane, queue 8.1, section 266) ----

    private static CssomSheetState? CssomSheetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return (GCHandle.FromIntPtr(priv).Target as CssomSheetHolder)?.State;
    }

    private static CssomRuleHolder? CssomRuleHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomRuleHolder;
    }

    private static CssomRuleListHolder? CssomRuleListHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomRuleListHolder;
    }

    private static CssomMediaListHolder? CssomMediaListHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomMediaListHolder;
    }

    // The structural rule-list parse behind replace()/replaceSync (ED 6.1.2
    // "parse a stylesheet's contents" as a surface parse: top-level rules
    // with nesting for the group rules, not the cascade's flattened model).
    // A rule survives only when its own shape is well-formed: a qualified
    // rule needs a valid selector prelude (per the engine's selector
    // parser) and @import rules never survive (the ED strips them from the
    // installed list). Unknown, @charset and @layer rules are dropped --
    // layers are later-lane surface (queue 8.x cascade work).
    private static List<CssomRule> ParseCssomRules(string text, CssomRule? parent, bool keyframes, bool keepImports) =>
        ParseCssomRulesCore(text, parent, keyframes, keepImports, out _);

    // The host's settle-cycle decision (G2): whether the CSSOM
    // parse of a style text keeps at least one @import. The
    // engine probe drops invalid-layer imports that the CSSOM
    // keeps, and the element still settles for those.
    internal static bool CssomTextHasImport(string text)
    {
        foreach (var rule in ParseCssomRules(text, null, keyframes: false, keepImports: true))
            if (CssomRuleHasImport(rule)) return true;
        return false;
    }

    private static bool CssomRuleHasImport(CssomRule rule)
    {
        if (rule.Kind == CssomRuleKind.Import) return true;
        foreach (var child in rule.Children)
            if (CssomRuleHasImport(child)) return true;
        return false;
    }

    private static List<CssomRule> ParseCssomRulesCore(string text, CssomRule? parent, bool keyframes, bool keepImports, out int end)
    {
        var rules = new List<CssomRule>();
        var clean = CssomStripComments(text);
        int i = 0;
        // The stop index trails the last completed rule (on the
        // comment-stripped text): an insertRule/appendRule
        // candidate with trailing garbage fails clean, while a
        // statement closed by EOF still completes.
        end = 0;
        while (true)
        {
            CssomSkipWs(clean, ref i);
            if (i >= clean.Length) break;
            if (clean[i] == '@')
            {
                int start = i;
                if (!CssomFindRuleEnd(clean, ref i, stopAtSemi: true, out bool isBrace))
                {
                    // EOF without a terminator or block: a
                    // statement head still completes (the missing
                    // ';' leniency insertRule relies on).
                    var tail = clean[start..].Trim();
                    if (tail.Length > 0) HandleCssomStatement(tail, rules, keepImports);
                    end = clean.Length;
                    break;
                }
                var head = clean[start..i].Trim();
                if (!isBrace)
                {
                    i++;
                    HandleCssomStatement(head, rules, keepImports);
                    end = i;
                    continue;
                }
                int kwEnd = start + 1;
                while (kwEnd < clean.Length && (char.IsLetterOrDigit(clean[kwEnd]) || clean[kwEnd] == '-')) kwEnd++;
                var keyword = clean[(start + 1)..kwEnd].ToLowerInvariant();
                var prelude = clean[kwEnd..i].Trim();
                var inner = CssomConsumeBlock(clean, ref i);
                HandleCssomBlock(keyword, prelude, inner, rules, parent, keepImports);
                end = i;
                continue;
            }
            int qstart = i;
            if (!CssomFindRuleEnd(clean, ref i, stopAtSemi: false, out bool qbrace) || !qbrace) break;
            var qprelude = clean[qstart..i].Trim();
            var qinner = CssomConsumeBlock(clean, ref i);
            if (keyframes)
            {
                if (!IsCssomKeyframeSelector(qprelude)) continue;
                rules.Add(new CssomRule { Kind = CssomRuleKind.Keyframe, Prelude = qprelude, Declarations = [.. CssStylesheet.ParseDeclarations(qinner)], Parent = parent });
                end = i;
                continue;
            }
            if (!IsCssomStylePrelude(qprelude)) continue;
            rules.Add(new CssomRule { Kind = CssomRuleKind.Style, Prelude = qprelude, Declarations = [.. CssStylesheet.ParseDeclarations(qinner)], Parent = parent });
            end = i;
        }
        return rules;
    }

    // Splits an @import prelude (after the URL) into its layer,
    // supports and media productions, in the measured (Chrome)
    // shape the lane pins: a valid bare `layer` mints the
    // anonymous layer (""), a valid layer(name) names it; an
    // INVALID layer production poisons the rest -- everything
    // after the URL parses as one media query list. Otherwise
    // an optional top-level supports(...) is lifted out and the
    // remainder is the media list.
    private static void ParseImportTail(string rest, out string? layer, out string? supports, out string media)
    {
        layer = null;
        supports = null;
        var tail = rest.Trim();
        if (TryCssomTakeLayer(tail, out var parsedLayer, out var afterLayer, out bool layerPoison))
        {
            if (layerPoison) { media = afterLayer; return; }
            layer = parsedLayer;
            tail = afterLayer;
        }
        var supportsAt = CssomFindTopLevelCall(tail, "supports");
        if (supportsAt >= 0)
        {
            var (content, after) = CssomExtractCall(tail, supportsAt);
            supports = content;
            tail = (tail[..supportsAt] + " " + tail[after..]).Trim();
        }
        if (layer is null && TryCssomTakeLayer(tail, out var lateLayer, out var lateAfter, out bool latePoison))
        {
            if (latePoison) { media = tail; return; }
            layer = lateLayer;
            tail = lateAfter;
        }
        media = tail;
    }

    // Consumes a leading layer production (`layer` or
    // `layer(name)` with a valid custom-ident name). Returns
    // false when no layer production leads; layerPoison is true
    // when a layer-looking production leads but is invalid, in
    // which case the whole tail parses as media.
    private static bool TryCssomTakeLayer(string tail, out string? layer, out string after, out bool layerPoison)
    {
        layer = null;
        after = tail;
        layerPoison = false;
        if (!tail.StartsWith("layer", StringComparison.OrdinalIgnoreCase)) return false;
        int k = "layer".Length;
        if (k < tail.Length && (char.IsLetterOrDigit(tail[k]) || tail[k] == '-' || tail[k] == '_')) return false;
        while (k < tail.Length && CssomIsWs(tail[k])) k++;
        if (k < tail.Length && tail[k] == '(')
        {
            // The layer name starts at the tail's head ("layer"
            // matched at offset zero above).
            var (content, end) = CssomExtractCall(tail, 0);
            var name = content.Trim();
            if (!IsCssomLayerName(name)) { layerPoison = true; return true; }
            layer = name;
            after = tail[end..].Trim();
            return true;
        }
        layer = "";
        after = tail[k..].Trim();
        return true;
    }

    private static bool IsCssomLayerName(string name)
    {
        if (name.Length == 0) return false;
        if (!(char.IsLetter(name[0]) || name[0] == '_' || name[0] == '-')) return false;
        for (int i = 1; i < name.Length; i++)
            if (!(char.IsLetterOrDigit(name[i]) || name[i] == '-' || name[i] == '_')) return false;
        return true;
    }

    // Finds a top-level `name(` call (depth zero, ASCII
    // case-insensitive); -1 when absent.
    private static int CssomFindTopLevelCall(string text, string name)
    {
        int depth = 0;
        for (int i = 0; i + name.Length < text.Length; i++)
        {
            char c = text[i];
            if (c == '"' || c == '\'')
            {
                int j = i + 1;
                while (j < text.Length && text[j] != c) { if (text[j] == '\\' && j + 1 < text.Length) j++; j++; }
                i = j;
                continue;
            }
            if (c == '(' || c == '[') depth++;
            else if ((c == ')' || c == ']') && depth > 0) depth--;
            else if (depth == 0 && (c == name[0] || c == char.ToUpperInvariant(name[0])))
            {
                if (text.AsSpan(i, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    int j = i + name.Length;
                    while (j < text.Length && CssomIsWs(text[j])) j++;
                    if (j < text.Length && text[j] == '(') return i;
                }
            }
        }
        return -1;
    }

    // Extracts the call at a known top-level offset (offset of
    // the name): returns the inner text and the offset past the
    // closing paren (unbalanced input closes at the end).
    private static (string Content, int After) CssomExtractCall(string text, int at)
    {
        int open = text.IndexOf('(', at);
        if (open < 0) return ("", text.Length);
        int depth = 0;
        int i = open;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"' || c == '\'')
            {
                int j = i + 1;
                while (j < text.Length && text[j] != c) { if (text[j] == '\\' && j + 1 < text.Length) j++; j++; }
                i = j + 1;
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0) return (text[(open + 1)..i], i + 1);
            }
            i++;
        }
        return (text[(open + 1)..], text.Length);
    }

    private static void HandleCssomStatement(string head, List<CssomRule> rules, bool keepImports)
    {
        int k = 1;
        while (k < head.Length && (char.IsLetterOrDigit(head[k]) || head[k] == '-')) k++;
        var keyword = head[1..k].ToLowerInvariant();
        if (keyword == "namespace")
        {
            var prelude = head[k..].Trim();
            if (prelude.Length > 0) rules.Add(new CssomRule { Kind = CssomRuleKind.Namespace, Prelude = prelude });
        }
        else if (keyword == "import" && keepImports)
        {
            var rule = ParseCssomImportRule(head[k..].Trim());
            if (rule is not null) rules.Add(rule);
        }
        else if (keyword == "layer")
        {
            var prelude = head[k..].Trim();
            if (prelude.Length > 0) rules.Add(new CssomRule { Kind = CssomRuleKind.LayerStatement, Prelude = CssomCollapseWs(prelude) });
        }
        // @import is stripped on constructed sheets (ED 6.1.2);
        // @charset and every other block-less at-rule are dropped.
    }

    // Parses an @import statement head (after the keyword) into
    // an Import rule: a url()/string URL, then the optional
    // layer, supports() and media productions. Null when the
    // head carries no usable URL (the statement is dropped).
    private static CssomRule? ParseCssomImportRule(string head)
    {
        var rest = head.Trim();
        string url;
        string after;
        if (rest.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var (content, end) = CssomExtractCall(rest, 0);
            url = CssomUnquote(content.Trim());
            after = end < rest.Length ? rest[end..] : "";
        }
        else if (rest.Length > 0 && (rest[0] == '"' || rest[0] == '\''))
        {
            int end = 1;
            while (end < rest.Length)
            {
                if (rest[end] == '\\') { end += 2; continue; }
                if (rest[end] == rest[0]) break;
                end++;
            }
            if (end >= rest.Length) return null;
            url = CssomUnquote(rest[..(end + 1)]);
            after = rest[(end + 1)..];
        }
        else return null;
        if (url.Length == 0) return null;
        ParseImportTail(after, out var layer, out var supports, out var media);
        var rule = new CssomRule
        {
            Kind = CssomRuleKind.Import,
            ImportHref = url,
            ImportLayer = layer,
            ImportSupports = supports,
            ImportMedia = NormalizeCssomMediaPrelude(media),
        };
        rule.ImportSheet = new CssomSheetState(null!) { Constructed = false, ParentSheet = null };
        rule.ImportSheet.MediaQueries.AddRange(SplitCssomMediaList(rule.ImportMedia));
        // data: imports resolve inline (the lane's imports are
        // empty data: URLs); remote imports fill on the host
        // path, and the child stays empty until then.
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            && TryDecodeCssomDataUrl(url, out var dataCss))
            rule.ImportSheet.Rules = ParseCssomRules(dataCss, null, keyframes: false, keepImports: false);
        return rule;
    }

    private static bool TryDecodeCssomDataUrl(string url, out string css)
    {
        css = "";
        int comma = url.IndexOf(',');
        if (comma < 0) return false;
        var meta = url[5..comma];
        var data = url[(comma + 1)..];
        try
        {
            if (meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                css = Encoding.UTF8.GetString(Convert.FromBase64String(data));
            else
                css = Uri.UnescapeDataString(data);
            return true;
        }
        catch { return false; }
    }

    private static string CssomUnquote(string text)
    {
        if (text.Length >= 2 && (text[0] == '"' || text[0] == '\'') && text[^1] == text[0])
            return text[1..^1].Replace("\\" + text[0], text[0].ToString());
        return text;
    }

    private static List<string> SplitCssomMediaList(string media)
    {
        var list = new List<string>();
        foreach (var part in CssomSplitTopLevel(media, ','))
        {
            var query = part.Trim();
            if (query.Length > 0) list.Add(query);
        }
        return list;
    }

    private static void HandleCssomBlock(string keyword, string prelude, string inner, List<CssomRule> rules, CssomRule? parent, bool keepImports)
    {
        switch (keyword)
        {
            case "media":
            case "supports":
            {
                var rule = new CssomRule
                {
                    Kind = keyword == "media" ? CssomRuleKind.Media : CssomRuleKind.Supports,
                    Prelude = keyword == "media" ? NormalizeCssomMediaPrelude(prelude) : prelude,
                    Parent = parent,
                };
                rule.Children = ParseCssomRules(inner, rule, keyframes: false, keepImports: false);
                foreach (var child in rule.Children) child.Parent = rule;
                rules.Add(rule);
                break;
            }
            case "keyframes":
            {
                if (prelude.Length == 0) break;
                // A quoted name that is a plain custom-ident
                // serializes unquoted (measured); reserved names
                // keep their quotes.
                var rule = new CssomRule { Kind = CssomRuleKind.Keyframes, Prelude = CssomNormalizeKeyframesName(prelude), Parent = parent };
                rule.Children = ParseCssomRules(inner, rule, keyframes: true, keepImports: false);
                foreach (var child in rule.Children) child.Parent = rule;
                rules.Add(rule);
                break;
            }
            case "font-face":
                rules.Add(new CssomRule { Kind = CssomRuleKind.FontFace, Prelude = "", Declarations = [.. CssStylesheet.ParseDeclarations(inner)], Parent = parent });
                break;
            case "page":
                rules.Add(new CssomRule { Kind = CssomRuleKind.Page, Prelude = prelude, Declarations = [.. CssStylesheet.ParseDeclarations(inner)], Parent = parent });
                break;
            case "container":
            {
                if (prelude.Length == 0) break;
                var rule = new CssomRule { Kind = CssomRuleKind.Container, Prelude = CssomCollapseWs(prelude), Parent = parent };
                ParseCssomContainerPrelude(rule);
                rule.Children = ParseCssomRules(inner, rule, keyframes: false, keepImports: false);
                foreach (var child in rule.Children) child.Parent = rule;
                rules.Add(rule);
                break;
            }
            case "layer":
            {
                var rule = new CssomRule { Kind = CssomRuleKind.LayerBlock, Prelude = CssomCollapseWs(prelude), Parent = parent };
                rule.Children = ParseCssomRules(inner, rule, keyframes: false, keepImports: false);
                foreach (var child in rule.Children) child.Parent = rule;
                rules.Add(rule);
                break;
            }
            case "scope":
            {
                if (prelude.Length == 0) break;
                var rule = new CssomRule { Kind = CssomRuleKind.Scope, Prelude = CssomCollapseWs(prelude), Parent = parent };
                rule.Children = ParseCssomRules(inner, rule, keyframes: false, keepImports: false);
                foreach (var child in rule.Children) child.Parent = rule;
                rules.Add(rule);
                break;
            }
            case "counter-style":
            {
                if (prelude.Length == 0) break;
                rules.Add(new CssomRule { Kind = CssomRuleKind.CounterStyle, Prelude = CssomCollapseWs(prelude), Declarations = [.. CssStylesheet.ParseDeclarations(inner)], Parent = parent });
                break;
            }
            case "font-feature-values":
            {
                var rule = ParseCssomFontFeatureValues(prelude, inner, parent);
                if (rule is not null) rules.Add(rule);
                break;
            }
            // @import/@charset/@namespace block forms and every
            // other block at-rule are dropped.
        }
    }

    private static readonly string[] CssomFontMapKinds =
    [
        "annotation", "styleset", "stylistic", "swash", "ornaments", "characterVariant",
    ];

    // Parses an @font-feature-values block into a rule: the family
    // name plus the six value maps (map kind -> name/values
    // entries in written order). Unknown map blocks and entries
    // without an integer value are dropped.
    private static CssomRule? ParseCssomFontFeatureValues(string prelude, string inner, CssomRule? parent)
    {
        var family = CssomUnquote(prelude.Trim());
        if (family.Length == 0) return null;
        var rule = new CssomRule { Kind = CssomRuleKind.FontFeatureValues, FontFamily = family, Parent = parent };
        var clean = CssomStripComments(inner);
        int i = 0;
        while (true)
        {
            CssomSkipWs(clean, ref i);
            if (i >= clean.Length) break;
            if (clean[i] != '@') break;
            int kwEnd = i + 1;
            while (kwEnd < clean.Length && (char.IsLetterOrDigit(clean[kwEnd]) || clean[kwEnd] == '-')) kwEnd++;
            var name = clean[(i + 1)..kwEnd].ToLowerInvariant();
            CssomSkipWs(clean, ref kwEnd);
            if (kwEnd >= clean.Length || clean[kwEnd] != '{') break;
            i = kwEnd;
            var body = CssomConsumeBlock(clean, ref i);
            var kind = CssomFontMapKinds.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (kind is null) continue;
            var entries = new List<(string Name, List<int> Values)>();
            foreach (var declaration in CssStylesheet.ParseDeclarations(body))
            {
                var values = new List<int>();
                foreach (var token in declaration.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) values.Add(v);
                if (values.Count > 0) entries.Add((declaration.Property, values));
            }
            if (!rule.FontMaps.TryGetValue(kind, out var existing)) rule.FontMaps[kind] = entries;
            else existing.AddRange(entries);
        }
        return rule;
    }

    // Splits an @container prelude into its optional name and
    // query: a leading parenthesised production means no name.
    private static void ParseCssomContainerPrelude(CssomRule rule)
    {
        var prelude = rule.Prelude.Trim();
        if (prelude.StartsWith('(')) { rule.ContainerName = ""; return; }
        int i = 0;
        while (i < prelude.Length && !CssomIsWs(prelude[i]) && prelude[i] != '(') i++;
        rule.ContainerName = prelude[..i];
        rule.Prelude = CssomCollapseWs(prelude);
    }

    private static bool IsCssomStylePrelude(string prelude)
    {
        if (prelude.Length == 0) return false;
        var bare = CssomStripStrings(prelude);
        if (bare.Contains(';') || bare.Contains('}')) return false;
        try { BrowserSelector.ParseList(prelude); return true; }
        catch
        {
            // The engine selector parser has no namespace syntax
            // (its gitlink stays pinned this round): a prelude
            // carrying a namespace bar is still a structural style
            // rule for the CSSOM, even though the cascade cannot
            // apply it yet (named remainder).
            return bare.Contains('|');
        }
    }

    private static bool IsCssomKeyframeSelector(string prelude)
    {
        if (prelude.Length == 0) return false;
        foreach (var part in CssomSplitTopLevel(prelude, ','))
        {
            var slot = part.Trim().ToLowerInvariant();
            if (slot is "from" or "to") continue;
            if (slot.EndsWith('%') && double.TryParse(slot[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 && v <= 100) continue;
            return false;
        }
        return true;
    }

    private static bool CssomIsWs(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    private static void CssomSkipWs(string t, ref int i)
    {
        while (i < t.Length && CssomIsWs(t[i])) i++;
    }

    private static void CssomSkipString(string t, ref int i)
    {
        char quote = t[i++];
        while (i < t.Length && t[i] != quote)
        {
            if (t[i] == '\\' && i + 1 < t.Length) i++;
            i++;
        }
        if (i < t.Length) i++;
    }

    private static string CssomStripComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"' || c == '\'')
            {
                int s = i;
                CssomSkipString(text, ref i);
                sb.Append(text, s, i - s);
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                i += 2;
                while (i < text.Length && !(text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/')) i++;
                if (i < text.Length) i += 2;
            }
            else { sb.Append(c); i++; }
        }
        return sb.ToString();
    }

    private static string CssomStripStrings(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"' || c == '\'')
            {
                int s = i;
                CssomSkipString(text, ref i);
                sb.Append(text, s, i - s);
            }
            else { sb.Append(c); i++; }
        }
        var kept = new StringBuilder(sb.Length);
        bool inStr = false;
        char q = '\0';
        foreach (char ch in sb.ToString())
        {
            if (inStr)
            {
                if (ch == q) inStr = false;
                continue;
            }
            if (ch == '"' || ch == '\'') { inStr = true; q = ch; continue; }
            kept.Append(ch);
        }
        return kept.ToString();
    }

    // Scans from i to the rule terminator at depth zero (strings honoured):
    // '{' always ends the scan; ';' only for at-rule heads. Advances i to
    // the terminator; on EOF returns false.
    private static bool CssomFindRuleEnd(string t, ref int i, bool stopAtSemi, out bool isBrace)
    {
        isBrace = false;
        while (i < t.Length)
        {
            char c = t[i];
            if (c == '"' || c == '\'') { CssomSkipString(t, ref i); continue; }
            if (c == '{') { isBrace = true; return true; }
            if (c == ';' && stopAtSemi) return true;
            i++;
        }
        return false;
    }

    // Consumes a balanced block with i on '{' (strings honoured, EOF closes);
    // returns the inner text and leaves i past the closing brace or at EOF.
    private static string CssomConsumeBlock(string t, ref int i)
    {
        int depth = 0;
        int start = i + 1;
        while (i < t.Length)
        {
            char c = t[i];
            if (c == '"' || c == '\'') { CssomSkipString(t, ref i); continue; }
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0) { var inner = t[start..i]; i++; return inner; }
            }
            i++;
        }
        return t[start..];
    }

    private static List<string> CssomSplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        int depthParen = 0;
        int depthBracket = 0;
        int start = 0;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"' || c == '\'') { CssomSkipString(text, ref i); continue; }
            if (c == '(') depthParen++;
            else if (c == ')') depthParen = Math.Max(0, depthParen - 1);
            else if (c == '[') depthBracket++;
            else if (c == ']') depthBracket = Math.Max(0, depthBracket - 1);
            else if (c == separator && depthParen == 0 && depthBracket == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
            i++;
        }
        parts.Add(text[start..]);
        return parts;
    }

    private static string CssomCollapseWs(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool pending = false;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"' || c == '\'')
            {
                if (pending && sb.Length > 0) sb.Append(' ');
                pending = false;
                int s = i;
                CssomSkipString(text, ref i);
                sb.Append(text, s, i - s);
                continue;
            }
            if (CssomIsWs(c)) pending = true;
            else
            {
                if (pending && sb.Length > 0) sb.Append(' ');
                pending = false;
                sb.Append(c);
            }
            i++;
        }
        return sb.ToString();
    }

    private static string NormalizeCssomSelector(string prelude)
    {
        var parts = new List<string>();
        foreach (var part in CssomSplitTopLevel(prelude, ','))
        {
            var slot = CssomStripBareUniversal(CssomCollapseWs(part.Trim()));
            if (slot.Length > 0) parts.Add(slot);
        }
        return string.Join(", ", parts);
    }

    // Serializes a bare universal selector away when it carries
    // a compound tail (`*.x` -> `.x`, the measured shape); a lone
    // `*` and the namespace forms (`*|*`, `svg|*`) are kept.
    private static string CssomStripBareUniversal(string selector)
    {
        var sb = new StringBuilder(selector.Length);
        int i = 0;
        while (i < selector.Length)
        {
            char c = selector[i];
            if (c == '"' || c == '\'')
            {
                int s = i;
                CssomSkipString(selector, ref i);
                sb.Append(selector, s, i - s);
                continue;
            }
            if (c == '*' && (i == 0 || (selector[i - 1] != '|' && selector[i - 1] != '*'))
                && i + 1 < selector.Length && (selector[i + 1] == '.' || selector[i + 1] == '#' || selector[i + 1] == '[' || selector[i + 1] == ':')
                && (i + 2 >= selector.Length || selector[i + 2] != '|'))
            {
                i++;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string NormalizeCssomMediaPrelude(string prelude)
    {
        var parts = new List<string>();
        foreach (var part in CssomSplitTopLevel(prelude, ','))
        {
            var query = part.Trim();
            if (query.Length == 0) continue;
            try { parts.Add(CssStylesheetParser.TryParseMediaCondition(query) is null ? "not all" : query); }
            catch { parts.Add("not all"); }
        }
        return string.Join(", ", parts);
    }

    private static void SetCssomMediaQueries(CssomSheetState state, string text)
    {
        state.MediaQueries.Clear();
        foreach (var part in CssomSplitTopLevel(text, ','))
        {
            var query = part.Trim();
            if (query.Length == 0) continue;
            try { state.MediaQueries.Add(CssStylesheetParser.TryParseMediaCondition(query) is null ? "not all" : query); }
            catch { state.MediaQueries.Add("not all"); }
        }
    }

    private static string SerializeCssomDeclarations(List<CssDeclaration> declarations)
    {
        var parts = new List<string>(declarations.Count);
        foreach (var d in declarations)
            parts.Add(d.Property + ": " + NormalizeCssomUrls(d.Value) + (d.Important ? " !important" : ""));
        return string.Join("; ", parts);
    }

    // ED 2.1 "serialize a URL": url() values serialize with the URL as a
    // string (quoted). The stored declaration values keep their authored
    // text, so the serialization quotes bare url() arguments here.
    private static string NormalizeCssomUrls(string value)
    {
        int at = IndexOfUrlOpen(value, 0);
        if (at < 0) return value;
        var sb = new StringBuilder(value.Length + 2);
        int i = 0;
        while (true)
        {
            int open = IndexOfUrlOpen(value, i);
            if (open < 0) { sb.Append(value, i, value.Length - i); break; }
            sb.Append(value, i, open - i + 4);
            int j = open + 4;
            while (j < value.Length && CssomIsWs(value[j])) j++;
            if (j < value.Length && (value[j] == '"' || value[j] == '\''))
            {
                int s = j;
                CssomSkipString(value, ref j);
                sb.Append(value, s, j - s);
                while (j < value.Length && CssomIsWs(value[j])) j++;
                if (j < value.Length && value[j] == ')') { sb.Append(')'); j++; }
                i = j;
                continue;
            }
            int close = value.IndexOf(')', j);
            if (close < 0) { sb.Append(value, j, value.Length - j); break; }
            sb.Append('"');
            sb.Append(value[j..close].Trim().Replace("\"", "\\\""));
            sb.Append("\")");
            i = close + 1;
        }
        return sb.ToString();
    }

    private static int IndexOfUrlOpen(string value, int start)
    {
        for (int i = start; i + 3 < value.Length; i++)
        {
            if ((value[i] is 'u' or 'U') && (value[i + 1] is 'r' or 'R') && (value[i + 2] is 'l' or 'L') && value[i + 3] == '(')
                return i;
        }
        return -1;
    }

    private static string SerializeCssomRule(CssomRule rule)
    {
        switch (rule.Kind)
        {
            case CssomRuleKind.Style:
            {
                var sel = NormalizeCssomSelector(rule.Prelude);
                var body = SerializeCssomDeclarations(rule.Declarations);
                return body.Length == 0 ? sel + " { }" : sel + " { " + body + "; }";
            }
            case CssomRuleKind.Keyframe:
            {
                var ksel = NormalizeCssomKeyframeSelector(rule.Prelude);
                var kbody = SerializeCssomDeclarations(rule.Declarations);
                return kbody.Length == 0 ? ksel + " { }" : ksel + " { " + kbody + "; }";
            }
            case CssomRuleKind.Media:
            case CssomRuleKind.Supports:
            case CssomRuleKind.Keyframes:
            {
                string head = rule.Kind switch
                {
                    CssomRuleKind.Media => "@media " + rule.Prelude,
                    CssomRuleKind.Supports => "@supports " + CssomCollapseWs(rule.Prelude),
                    _ => "@keyframes " + CssomCollapseWs(rule.Prelude),
                };
                if (rule.Children.Count == 0) return head + " {\n}";
                var sb = new StringBuilder(head + " {\n");
                for (int ci = 0; ci < rule.Children.Count; ci++)
                {
                    sb.Append("  ");
                    sb.Append(SerializeCssomRule(rule.Children[ci]).Replace("\n", "\n  "));
                    sb.Append(ci + 1 < rule.Children.Count ? "\n" : "\n}");
                }
                return sb.ToString();
            }
            case CssomRuleKind.FontFace:
            {
                var fbody = SerializeCssomDeclarations(rule.Declarations);
                return fbody.Length == 0 ? "@font-face { }" : "@font-face { " + fbody + "; }";
            }
            case CssomRuleKind.Page:
            {
                var pbody = SerializeCssomDeclarations(rule.Declarations);
                var phead = rule.Prelude.Length == 0 ? "@page" : "@page " + CssomCollapseWs(rule.Prelude);
                return pbody.Length == 0 ? phead + " { }" : phead + " { " + pbody + "; }";
            }
            case CssomRuleKind.Import:
            {
                return SerializeCssomImportRule(rule);
            }
            case CssomRuleKind.Container:
            case CssomRuleKind.LayerBlock:
            case CssomRuleKind.Scope:
            {
                string head = rule.Kind switch
                {
                    CssomRuleKind.Container => "@container " + rule.Prelude,
                    CssomRuleKind.LayerBlock => rule.Prelude.Length == 0 ? "@layer" : "@layer " + rule.Prelude,
                    _ => "@scope " + rule.Prelude,
                };
                if (rule.Children.Count == 0) return head + " {\n}";
                var sb = new StringBuilder(head + " {\n");
                for (int ci = 0; ci < rule.Children.Count; ci++)
                {
                    sb.Append("  ");
                    sb.Append(SerializeCssomRule(rule.Children[ci]).Replace("\n", "\n  "));
                    sb.Append(ci + 1 < rule.Children.Count ? "\n" : "\n}");
                }
                return sb.ToString();
            }
            case CssomRuleKind.LayerStatement:
            {
                return "@layer " + CssomCollapseWs(rule.Prelude) + ";";
            }
            case CssomRuleKind.CounterStyle:
            {
                var cbody = SerializeCssomDeclarations(rule.Declarations);
                var chead = "@counter-style " + CssomCollapseWs(rule.Prelude);
                return cbody.Length == 0 ? chead + " { }" : chead + " { " + cbody + "; }";
            }
            case CssomRuleKind.FontFeatureValues:
            {
                var family = rule.FontFamily.Any(char.IsWhiteSpace) && !(rule.FontFamily.StartsWith('"') || rule.FontFamily.StartsWith('\''))
                    ? "\"" + rule.FontFamily.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
                    : rule.FontFamily;
                var sb = new StringBuilder("@font-feature-values " + family + " {");
                foreach (var kind in CssomFontMapKinds)
                {
                    if (!rule.FontMaps.TryGetValue(kind, out var entries) || entries.Count == 0) continue;
                    sb.Append("\n  @" + kind + " {");
                    foreach (var entry in entries)
                    {
                        sb.Append("\n    ");
                        sb.Append(entry.Name);
                        sb.Append(": ");
                        sb.Append(string.Join(" ", entry.Values));
                        sb.Append(';');
                    }
                    sb.Append("\n  }");
                }
                sb.Append("\n}");
                return sb.ToString();
            }
            default:
            {
                // The URL serializes quoted (measured); the prefix,
                // when declared, leads.
                CssomSplitNamespace(rule.Prelude, out var nsPrefix, out var nsUri);
                var nsHead = nsPrefix is null ? "" : nsPrefix + " ";
                return "@namespace " + nsHead + "url(\"" + nsUri.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\");";
            }
        }
    }

    // Serializes an @import rule: url() always quoted (the
    // measured shape), then the layer, supports() and media
    // productions that survived the parse, space-joined.
    private static string SerializeCssomImportRule(CssomRule rule)
    {
        var sb = new StringBuilder("@import url(\"");
        sb.Append(rule.ImportHref.Replace("\\", "\\\\").Replace("\"", "\\\""));
        sb.Append('"');
        sb.Append(')');
        if (rule.ImportLayer is not null) sb.Append(rule.ImportLayer.Length == 0 ? " layer" : " layer(" + rule.ImportLayer + ")");
        if (rule.ImportSupports is not null) sb.Append(" supports(" + rule.ImportSupports + ")");
        if (rule.ImportMedia.Length > 0) sb.Append(' ').Append(rule.ImportMedia);
        sb.Append(';');
        return sb.ToString();
    }

    private static int CssomRuleType(CssomRuleKind kind) => kind switch
    {
        CssomRuleKind.Style => 1,
        CssomRuleKind.Import => 3,
        CssomRuleKind.Media => 4,
        CssomRuleKind.FontFace => 5,
        CssomRuleKind.Page => 6,
        CssomRuleKind.Keyframes => 7,
        CssomRuleKind.Keyframe => 8,
        CssomRuleKind.Namespace => 10,
        CssomRuleKind.CounterStyle => 11,
        CssomRuleKind.Supports => 12,
        CssomRuleKind.FontFeatureValues => 14,
        _ => 0,
    };

    private static string CssomRuleInterfaceName(CssomRuleKind kind) => kind switch
    {
        CssomRuleKind.Style => "CSSStyleRule",
        CssomRuleKind.Media => "CSSMediaRule",
        CssomRuleKind.Supports => "CSSSupportsRule",
        CssomRuleKind.FontFace => "CSSFontFaceRule",
        CssomRuleKind.Page => "CSSPageRule",
        CssomRuleKind.Keyframes => "CSSKeyframesRule",
        CssomRuleKind.Keyframe => "CSSKeyframeRule",
        CssomRuleKind.Import => "CSSImportRule",
        CssomRuleKind.Container => "CSSContainerRule",
        CssomRuleKind.LayerBlock => "CSSLayerBlockRule",
        CssomRuleKind.LayerStatement => "CSSLayerStatementRule",
        CssomRuleKind.Scope => "CSSScopeRule",
        CssomRuleKind.CounterStyle => "CSSCounterStyleRule",
        CssomRuleKind.FontFeatureValues => "CSSFontFeatureValuesRule",
        _ => "CSSNamespaceRule",
    };

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] StyleSheetValues() =>
    [
        ("type", getSheetType, null, 2),
        ("href", getSheetHref, null, 2),
        ("ownerNode", getSheetOwnerNode, null, 2),
        ("parentStyleSheet", getSheetParent, null, 2),
        ("title", getSheetTitle, null, 2),
        ("media", getSheetMedia, setSheetMedia, 0),
        ("disabled", getSheetDisabled, setSheetDisabled, 0),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssStyleSheetValues() =>
    [
        ("ownerRule", getCssOwnerRule, null, 2),
        ("cssRules", getCssRules, null, 2),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssStyleSheetFunctions() =>
    [
        ("replace", callCssReplace, 0),
        ("replaceSync", callCssReplaceSync, 0),
        ("insertRule", callCssInsertRule, 0),
        ("deleteRule", callCssDeleteRule, 0),
    ];

    // Grouping rules (media, supports, container, scope, layer
    // block) carry the nested list and its mutation pair; the
    // keyframes rule carries the same list plus its own keyed
    // surface below.
    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssGroupingRuleValues() =>
    [
        ("cssRules", getRuleChildren, null, 2),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssGroupingRuleFunctions() =>
    [
        ("insertRule", callGroupingInsertRule, 0),
        ("deleteRule", callGroupingDeleteRule, 0),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssStyleRuleValues() =>
    [
        ("selectorText", getStyleRuleSelector, setStyleRuleSelector, 0),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssKeyframeRuleValues() =>
    [
        ("keyText", getKeyframeKey, setKeyframeKey, 0),
        // [PutForwards=cssText]: assigning the style forwards to
        // the declaration block's cssText (measured).
        ("style", getRuleStyle, setRuleStyleForward, 0),
    ];

    // The declaration object over a rule's block (keyframe
    // `style`): named reads/writes map to the rule's
    // declarations, cssText round-trips the whole block, and
    // edits push the sheet override like any rule mutation.
    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssRuleStyleValues() =>
    [
        ("cssText", getRuleStyleText, setRuleStyleText, 0),
        ("length", getRuleStyleLength, null, 2),
        ("parentRule", getRuleStyleParent, null, 2),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssRuleStyleFunctions() =>
    [
        ("setProperty", callRuleStyleSetProperty, 0),
        ("getPropertyValue", callRuleStyleGetPropertyValue, 0),
        ("getPropertyPriority", callRuleStyleGetPropertyPriority, 0),
        ("removeProperty", callRuleStyleRemoveProperty, 0),
        ("item", callRuleStyleItem, 0),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssKeyframesRuleValues() =>
    [
        ("name", getKeyframesName, setKeyframesName, 0),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssKeyframesRuleFunctions() =>
    [
        ("appendRule", callKeyframesAppendRule, 0),
        ("findRule", callKeyframesFindRule, 0),
        ("deleteRule", callKeyframesDeleteRule, 0),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssImportRuleValues() =>
    [
        ("href", getImportHref, null, 2),
        ("layerName", getImportLayerName, null, 2),
        ("media", getImportMedia, null, 2),
        ("styleSheet", getImportSheet, null, 2),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssContainerRuleValues() =>
    [
        ("containerName", getContainerName, null, 2),
        ("containerQuery", getContainerQuery, null, 2),
        ("conditionText", getContainerCondition, null, 2),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssConditionRuleValues() =>
    [
        ("conditionText", getConditionCondition, null, 2),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssNamespaceRuleValues() =>
    [
        ("prefix", getNamespacePrefix, null, 2),
        ("namespaceURI", getNamespaceUri, null, 2),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssFontFeatureValuesValues() =>
    [
        ("fontFamily", getFontFamily, setFontFamily, 0),
        ("annotation", getFontMapAnnotation, null, 2),
        ("styleset", getFontMapStyleset, null, 2),
        ("stylistic", getFontMapStylistic, null, 2),
        ("swash", getFontMapSwash, null, 2),
        ("ornaments", getFontMapOrnaments, null, 2),
        ("characterVariant", getFontMapCharacterVariant, null, 2),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssFontFeatureValuesMapValues() =>
    [
        ("size", getFontMapSize, null, 2),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssFontFeatureValuesMapFunctions() =>
    [
        ("get", callFontMapGet, 0),
        ("set", callFontMapSet, 0),
        ("delete", callFontMapDelete, 0),
        ("has", callFontMapHas, 0),
        ("clear", callFontMapClear, 0),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssRuleValues() =>
    [
        ("cssText", getRuleCssText, setRuleCssText, 0),
        ("parentRule", getRuleParent, null, 2),
        ("parentStyleSheet", getRuleSheet, null, 2),
        ("type", getRuleType, null, 2),
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CssMediaListValues() => [];

    private (string, CallAsFunctionCallback, uint)[] CssRuleListFunctions() =>
    [
        ("item", callCssRuleListItem, 0),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssChildRuleListFunctions() =>
    [
        ("item", callCssChildListItem, 0),
    ];

    private (string, CallAsFunctionCallback, uint)[] CssMediaListFunctions() =>
    [
        ("item", callCssMediaListItem, 0),
    ];

    private IntPtr CreateCssomIndexedClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions, HasPropertyCallback has, GetPropertyCallback get, SetPropertyCallback? set = null)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            attributes = 1,
            className = AllocUtf8(name),
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            hasProperty = Marshal.GetFunctionPointerForDelegate(has),
            getProperty = Marshal.GetFunctionPointerForDelegate(get),
            setProperty = set is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(set),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    // Chains the nested-list class's prototype under the
    // registered CSSRuleList interface prototype (see the
    // install site): shared interface, distinct callbacks.
    private void AdoptChildRuleListPrototype()
    {
        var probe = JSObjectMake(context, cssChildRuleListClass, IntPtr.Zero);
        var childPrototype = JSObjectGetPrototype(context, probe);
        JSObjectSetPrototype(context, childPrototype, cssRuleListPrototype);
        RootSplicedClassPrototype(childPrototype);
    }

    private IntPtr CreateCssomRuleSubclass(string name,
        (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] extraValues,
        (string, CallAsFunctionCallback, uint)[] extraFunctions)
    {
        var cls = CreateClass(name, extraValues, extraFunctions, cssRuleClass);
        MakeInterface(name, cssRulePrototype, InterfaceKind.Illegal);
        AdoptClassPrototype(cls, name, cssRulePrototype);
        return cls;
    }

    // Grouping subclasses add the nested list and its mutation
    // pair (plus per-kind extras) to the inherited rule members;
    // the base members ride the parent-class chain, as the plain
    // subclasses' empty tables already rely on.
    private IntPtr CreateCssomGroupingSubclass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] extra)
    {
        var cls = CreateClass(name, [.. CssGroupingRuleValues(), .. extra], CssGroupingRuleFunctions(), cssRuleClass);
        MakeInterface(name, cssRulePrototype, InterfaceKind.Illegal);
        AdoptClassPrototype(cls, name, cssRulePrototype);
        return cls;
    }

    private void InstallCssStyleSheet()
    {
        var objectProto = EvaluateFunction("(Object.prototype)");
        styleSheetClass = CreateClass("StyleSheet", StyleSheetValues(), []);
        MakeInterface("StyleSheet", IntPtr.Zero, InterfaceKind.Illegal);
        var styleProto = AdoptClassPrototype(styleSheetClass, "StyleSheet", objectProto);
        cssStyleSheetClass = CreateClass("CSSStyleSheet", CssStyleSheetValues(), CssStyleSheetFunctions(), styleSheetClass);
        var cssShell = MakeInterface("CSSStyleSheet", styleProto, InterfaceKind.CssStyleSheet);
        AdoptClassPrototype(cssStyleSheetClass, "CSSStyleSheet", styleProto);
        cssRuleClass = CreateClass("CSSRule", CssRuleValues(), []);
        MakeInterface("CSSRule", objectProto, InterfaceKind.Illegal);
        cssRulePrototype = AdoptClassPrototype(cssRuleClass, "CSSRule", objectProto);
        var ruleCtor = GetGlobalProp("CSSRule");
        (string, double)[] consts =
        [
            ("STYLE_RULE", 1), ("CHARSET_RULE", 2), ("IMPORT_RULE", 3), ("MEDIA_RULE", 4),
            ("FONT_FACE_RULE", 5), ("PAGE_RULE", 6), ("KEYFRAMES_RULE", 7), ("KEYFRAME_RULE", 8),
            ("MARGIN_RULE", 9), ("NAMESPACE_RULE", 10), ("COUNTER_STYLE_RULE", 11), ("SUPPORTS_RULE", 12),
            ("FONT_FEATURE_VALUES_RULE", 14),
        ];
        foreach (var (codeName, codeValue) in consts)
        {
            var value = JSValueMakeNumber(context, codeValue);
            SetProp(ruleCtor, codeName, value);
            SetProp(cssRulePrototype, codeName, value);
        }
        cssStyleRuleClass = CreateCssomRuleSubclass("CSSStyleRule", CssStyleRuleValues(), []);
        cssMediaRuleClass = CreateCssomGroupingSubclass("CSSMediaRule", CssConditionRuleValues());
        cssSupportsRuleClass = CreateCssomGroupingSubclass("CSSSupportsRule", CssConditionRuleValues());
        cssFontFaceRuleClass = CreateCssomRuleSubclass("CSSFontFaceRule", [], []);
        cssPageRuleClass = CreateCssomRuleSubclass("CSSPageRule", [], []);
        cssKeyframeRuleClass = CreateCssomRuleSubclass("CSSKeyframeRule", CssKeyframeRuleValues(), []);
        cssNamespaceRuleClass = CreateCssomRuleSubclass("CSSNamespaceRule", CssNamespaceRuleValues(), []);
        CreateCssomRuleSubclass("CSSConditionRule", [], []);
        cssImportRuleClass = CreateCssomRuleSubclass("CSSImportRule", CssImportRuleValues(), []);
        cssContainerRuleClass = CreateCssomGroupingSubclass("CSSContainerRule", CssContainerRuleValues());
        cssLayerBlockRuleClass = CreateCssomGroupingSubclass("CSSLayerBlockRule", []);
        cssLayerStatementRuleClass = CreateCssomRuleSubclass("CSSLayerStatementRule", [], []);
        cssScopeRuleClass = CreateCssomGroupingSubclass("CSSScopeRule", []);
        cssCounterStyleRuleClass = CreateCssomRuleSubclass("CSSCounterStyleRule", [], []);
        cssFontFeatureValuesRuleClass = CreateCssomRuleSubclass("CSSFontFeatureValuesRule", CssFontFeatureValuesValues(), []);
        cssFontFeatureValuesMapClass = CreateClass("CSSFontFeatureValuesMap", CssFontFeatureValuesMapValues(), CssFontFeatureValuesMapFunctions());
        MakeInterface("CSSFontFeatureValuesMap", objectProto, InterfaceKind.Illegal);
        AdoptClassPrototype(cssFontFeatureValuesMapClass, "CSSFontFeatureValuesMap", objectProto);
        // The rule-declaration object (keyframe `style`) carries
        // its own members; it answers the shared
        // CSSStyleDeclaration interface (registered by the inline
        // style installer) without re-registering it.
        cssRuleStyleClass = CreateCssomIndexedClass("CSSRuleStyleDeclaration", CssRuleStyleValues(), CssRuleStyleFunctions(),
            hasRuleStyleProperty, getRuleStyleProperty, setRuleStyleProperty);
        // The keyframes rule is indexed (length plus the child
        // positions) as well as a rule: its class carries the
        // grouping list, the keyed functions and the indexed
        // callbacks, then adopts the rule prototype.
        cssKeyframesRuleClass = CreateCssomIndexedClass("CSSKeyframesRule",
            [.. CssRuleValues(), .. CssGroupingRuleValues(), .. CssKeyframesRuleValues()], CssKeyframesRuleFunctions(),
            hasKeyframesRuleProperty, getKeyframesRuleProperty);
        MakeInterface("CSSKeyframesRule", cssRulePrototype, InterfaceKind.Illegal);
        AdoptClassPrototype(cssKeyframesRuleClass, "CSSKeyframesRule", cssRulePrototype);
        cssRuleListClass = CreateCssomIndexedClass("CSSRuleList", [], CssRuleListFunctions(), hasCssRuleListProperty, getCssRuleListProperty);
        MakeInterface("CSSRuleList", objectProto, InterfaceKind.Illegal);
        cssRuleListPrototype = AdoptClassPrototype(cssRuleListClass, "CSSRuleList", objectProto);
        // Nested lists share the CSSRuleList interface (one
        // interface for sheet and grouping children); the class
        // differs so the indexed callbacks read the parent. The
        // child's prototype chains under the registered
        // interface prototype WITHOUT re-registering it (a second
        // AdoptClassPrototype would repoint CSSRuleList.prototype
        // and break the 266 chain pin).
        cssChildRuleListClass = CreateCssomIndexedClass("CSSChildRuleList", [], CssChildRuleListFunctions(), hasCssChildListProperty, getCssChildListProperty);
        AdoptChildRuleListPrototype();
        styleSheetListClass = CreateCssomIndexedClass("StyleSheetList", [], CssSheetListFunctions(), hasCssSheetListProperty, getCssSheetListProperty);
        MakeInterface("StyleSheetList", objectProto, InterfaceKind.Illegal);
        AdoptClassPrototype(styleSheetListClass, "StyleSheetList", objectProto);
        cssMediaListClass = CreateCssomIndexedClass("MediaList", CssMediaListValues(), CssMediaListFunctions(), hasCssMediaListProperty, getCssMediaListProperty, setCssMediaListProperty);
        MakeInterface("MediaList", objectProto, InterfaceKind.Illegal);
        AdoptClassPrototype(cssMediaListClass, "MediaList", objectProto);
        // 8.2: the host half of the adoptedStyleSheets ObservableArray
        // surface (the script half is the evaluated glue below).
        SetGlobal("__nctAdoptedCheck", MakeHostFunction("adoptedCheck"));
        SetGlobal("__nctAdoptedCommit", MakeHostFunction("adoptedCommit"));
        SetGlobal("__nctAdoptedSnapshot", MakeHostFunction("adoptedSnapshot"));
        EvalAdoptedGlue();
    }

    private IntPtr ConstructCssStyleSheetFromHost(IntPtr ctx, IntPtr[] args)
    {
        string? baseUrl = null;
        string mediaText = "";
        bool disabled = false;
        if (args.Length >= 1)
        {
            var opt = args[0];
            if (!JSValueIsUndefined(ctx, opt) && !JSValueIsNull(ctx, opt))
            {
                if (!JSValueIsObject(ctx, opt)) return JSValueMakeUndefined(ctx);
                var b = GetNamedProp(ctx, opt, "baseURL");
                if (!JSValueIsUndefined(ctx, b) && !JSValueIsNull(ctx, b)) baseUrl = ToManagedString(ctx, b);
                var m = GetNamedProp(ctx, opt, "media");
                if (!JSValueIsUndefined(ctx, m))
                {
                    mediaText = CssomMediaListHolderOf(m) is { } mh
                        ? string.Join(", ", mh.Sheet.MediaQueries)
                        : ToManagedString(ctx, m);
                }
                var d = GetNamedProp(ctx, opt, "disabled");
                if (!JSValueIsUndefined(ctx, d)) disabled = JSValueToBoolean(ctx, d);
            }
        }
        var state = new CssomSheetState(this) { BaseUrl = baseUrl, Disabled = disabled };
        SetCssomMediaQueries(state, mediaText);
        var obj = JSObjectMake(ctx, cssStyleSheetClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomSheetHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        return obj;
    }

    // The ED's replace-time steps (6.1.2): reject when the receiver is not a
    // constructed sheet or a replacement is already in flight, otherwise
    // parse, strip @import rules (the parse never installs them), install,
    // and resolve with the sheet. The parse is synchronous CPU work, so the
    // observable order matches the measured one: every call resolves, the
    // last call's text wins, and no NotAllowedError surfaces between two
    // back-to-back replaces (the review's Chrome 158 probes).
    // Drops every wrapper a reparse invalidates (rule, child
    // list and font-map objects): the state object itself
    // survives, so sheet identity is preserved across edits.
    private static void UnprotectCssomStateWrappers(CssomSheetState state)
    {
        foreach (var old in state.RuleWrappers.Values) JSValueUnprotect(state.Bindings.context, old);
        state.RuleWrappers.Clear();
        foreach (var old in state.ChildListWrappers.Values) JSValueUnprotect(state.Bindings.context, old);
        state.ChildListWrappers.Clear();
        foreach (var old in state.FontMapWrappers.Values) JSValueUnprotect(state.Bindings.context, old);
        state.FontMapWrappers.Clear();
        foreach (var old in state.RuleStyleWrappers.Values) JSValueUnprotect(state.Bindings.context, old);
        state.RuleStyleWrappers.Clear();
    }

    private static void InstallCssomRules(CssomSheetState state, string text)
    {
        UnprotectCssomStateWrappers(state);
        state.Rules = ParseCssomRules(text, null, keyframes: false, keepImports: false);
        // 8.2: replace()/replaceSync() on an adopted sheet take
        // effect in the rendered cascade, so an install on an
        // adopted sheet invalidates like any adoption change.
        state.Bindings.NotifyAdoptedChangedIfAdopted(state);
    }

    private static IntPtr CallCssReplace(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = CssomSheetOf(thisObject);
        if (state is null)
            return SettledNativePromise(ctx, MakeCssomDOMException(ctx, "NotAllowedError", "replace() requires a constructed stylesheet."), reject: true);
        string text = count < 1 ? "undefined" : ToManagedString(ctx, ReadArg(arguments, 0));
        if (state.DisallowModification)
            return SettledNativePromise(ctx, MakeCssomDOMException(ctx, "NotAllowedError", "replace() cannot run while a replacement is in flight."), reject: true);
        state.DisallowModification = true;
        try { InstallCssomRules(state, text); }
        finally { state.DisallowModification = false; }
        return SettledNativePromise(ctx, state.Self, reject: false);
    }

    private static IntPtr CallCssReplaceSync(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = CssomSheetOf(thisObject);
        if (state is null)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation.");
            return JSValueMakeUndefined(ctx);
        }
        if (count < 1)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'replaceSync' on 'CSSStyleSheet': 1 argument required, but only 0 present.");
            return JSValueMakeUndefined(ctx);
        }
        if (state.DisallowModification)
        {
            exception = MakeCssomDOMException(ctx, "NotAllowedError", "replaceSync() cannot run while a replacement is in flight.");
            return JSValueMakeUndefined(ctx);
        }
        InstallCssomRules(state, ToManagedString(ctx, ReadArg(arguments, 0)));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr MakeCssomDOMException(IntPtr ctx, string name, string message)
    {
        var ctor = GetGlobalPropStatic(ctx, "DOMException");
        if (ctor != IntPtr.Zero && JSValueIsObject(ctx, ctor))
        {
            var args = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(args, MakeString(ctx, message));
                Marshal.WriteIntPtr(args + IntPtr.Size, MakeString(ctx, name));
                var error = JSObjectCallAsConstructor(ctx, ctor, 2, args, out var ctorEx);
                if (ctorEx == IntPtr.Zero && error != IntPtr.Zero) return error;
            }
            finally { Marshal.FreeHGlobal(args); }
        }
        return MakeNamedErrorStatic(ctx, name, message);
    }

    private static IntPtr GetSheetType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, "text/css");
    }

    private static IntPtr GetSheetHref(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, state.Bindings.navigation?.CurrentUrl ?? "about:blank");
    }

    private static IntPtr GetSheetOwnerNode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (state.OwnerNode is null) return JSValueMakeNull(ctx);
        return state.Bindings.WrapElement(state.OwnerNode);
    }

    private static IntPtr GetSheetParent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (state.ParentSheet is null) return JSValueMakeNull(ctx);
        return state.Bindings.GetCssomSheetWrapper(ctx, state.ParentSheet);
    }

    private static IntPtr GetSheetTitle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetSheetMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return state.Bindings.GetCssomMediaWrapper(ctx, state);
    }

    private static bool SetSheetMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        SetCssomMediaQueries(state, CssomMediaListHolderOf(value) is { } mh ? string.Join(", ", mh.Sheet.MediaQueries) : ToManagedString(ctx, value));
        // 8.2: a media change on an adopted sheet can enter or leave
        // the cascade, so it invalidates like any adoption change.
        state.Bindings.NotifyAdoptedChangedIfAdopted(state);
        return true;
    }

    private static IntPtr GetSheetDisabled(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeBoolean(ctx, state.Disabled);
    }

    private static bool SetSheetDisabled(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        state.Disabled = JSValueToBoolean(ctx, value);
        // 8.2: a disabled flip on an adopted sheet enters or leaves
        // the cascade, so it invalidates like any adoption change.
        state.Bindings.NotifyAdoptedChangedIfAdopted(state);
        return true;
    }

    private static IntPtr GetCssOwnerRule(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetCssRules(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return state.Bindings.GetCssomRuleListWrapper(ctx, state);
    }

    private static IntPtr GetRuleCssText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, SerializeCssomRule(holder.Rule));
    }

    private static bool SetRuleCssText(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        return true;
    }

    private static IntPtr GetRuleParent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (holder.Rule.Parent is not { } parent) return JSValueMakeNull(ctx);
        return holder.Sheet.Bindings.GetCssomRuleWrapper(ctx, holder.Sheet, parent);
    }

    private static IntPtr GetRuleSheet(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        // A removed rule is detached: its parentStyleSheet is
        // null, while a kept rule answers its sheet even through
        // a grouping parent (the sheet owns every rule in it).
        if (!CssomRuleAttached(holder.Sheet, holder.Rule)) return JSValueMakeNull(ctx);
        return holder.Sheet.Self;
    }

    private static bool CssomRuleAttached(CssomSheetState sheet, CssomRule rule)
    {
        var root = rule;
        while (root.Parent is not null) root = root.Parent;
        return sheet.Rules.Contains(root);
    }

    private static CssomChildListHolder? CssomChildListHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomChildListHolder;
    }

    private static CssomSheetListHolder? CssomSheetListHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomSheetListHolder;
    }

    private (string, CallAsFunctionCallback, uint)[] CssSheetListFunctions() =>
    [
        ("item", callCssSheetListItem, 0),
    ];

    // ---- Document sheets (G2: the sheet model for <style>) ----

    private readonly Dictionary<BrowserDocument.Node, CssomSheetState> documentSheetStates = new();
    private readonly Dictionary<BrowserDocument, IntPtr> styleSheetListWrappers = new();

    private IntPtr GetCssomSheetWrapper(IntPtr ctx, CssomSheetState state)
    {
        if (state.Self != IntPtr.Zero) return state.Self;
        var obj = JSObjectMake(ctx, cssStyleSheetClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomSheetHolder(state))));
        JSValueProtect(ctx, obj);
        state.Self = obj;
        return obj;
    }

    // The live document order of <style> sheets: every connected
    // style element contributes its parsed state (re-parsed when
    // its text changes, which also drops a script override the
    // new text supersedes).
    private List<CssomSheetState> CollectDocumentSheets(BrowserDocument doc)
    {
        var list = new List<CssomSheetState>();
        foreach (var node in doc.Descendants(doc.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            if (!string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(GetDocumentSheetState(doc, node));
        }
        return list;
    }

    private CssomSheetState GetDocumentSheetState(BrowserDocument doc, BrowserDocument.Node node)
    {
        if (!documentSheetStates.TryGetValue(node, out var state))
        {
            state = new CssomSheetState(this) { Constructed = false, OwnerNode = node };
            documentSheetStates[node] = state;
        }
        var text = TextContentOf(doc, node);
        if (state.ParsedText != text)
        {
            UnprotectCssomStateWrappers(state);
            if (state.HasOverride) { network?.SetDocumentSheetOverride(node.Id, null); styleOverrideText.Remove(node.Id); state.HasOverride = false; }
            state.MediaQueries.Clear();
            if (node.GetAttribute("media") is { } mediaAttr && mediaAttr.Trim().Length > 0)
                state.MediaQueries.AddRange(SplitCssomMediaList(NormalizeCssomMediaPrelude(mediaAttr)));
            state.Rules = ParseCssomRules(text, null, keyframes: false, keepImports: true);
            FixupCssomImports(state);
            state.ParsedText = text;
        }
        return state;
    }

    private void FixupCssomImports(CssomSheetState state)
    {
        foreach (var rule in state.Rules) FixupCssomImportRule(state, rule);
    }

    private void FixupCssomImportRule(CssomSheetState owner, CssomRule rule)
    {
        if (rule.Kind == CssomRuleKind.Import && rule.ImportSheet is { } child)
        {
            child.Bindings = owner.Bindings;
            child.ParentSheet = owner;
            foreach (var nested in child.Rules) FixupCssomImportRule(child, nested);
        }
        foreach (var kid in rule.Children) FixupCssomImportRule(owner, kid);
    }

    // A script mutation of a document sheet (insert/delete, a
    // selector/name/media write) pushes the serialized sheet to
    // the host as an override: the host swaps it into the cascade
    // inputs synchronously, and the computed snapshot observes
    // the mutation after the next style pass (checks relayout
    // between the mutation and the read, as in 275).
    // Import children push through their root document sheet.
    private void NoteDocumentSheetMutation(CssomSheetState state)
    {
        var root = state;
        while (root.ParentSheet is not null) root = root.ParentSheet;
        if (root.OwnerNode is null) return;
        var text = string.Join("\n", root.Rules.Select(SerializeCssomRule));
        root.HasOverride = true;
        styleOverrideText[root.OwnerNode.Id] = text;
        network?.SetDocumentSheetOverride(root.OwnerNode.Id, text);
    }

    private static IntPtr GetStyleSheets(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = SafeTargetOf(obj);
        if (target is null || !target.Bindings.Classify(target.Node).IsDocument)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return target.Bindings.GetStyleSheetsWrapper(ctx, target);
    }

    private IntPtr GetStyleSheetsWrapper(IntPtr ctx, Target target)
    {
        var doc = DocOf(target);
        if (!styleSheetListWrappers.TryGetValue(doc, out var cached))
        {
            cached = JSObjectMake(ctx, styleSheetListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomSheetListHolder(this, doc))));
            JSValueProtect(ctx, cached);
            styleSheetListWrappers[doc] = cached;
        }
        return cached;
    }

    private static IntPtr GetStyleElementSheet(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = SafeTargetOf(obj);
        if (target is null || target.Node.Kind != BrowserNodeKind.Element
            || !string.Equals(target.Node.Name, "style", StringComparison.OrdinalIgnoreCase))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var bindings = target.Bindings;
        var state = bindings.GetDocumentSheetState(bindings.DocOf(target), target.Node);
        return bindings.GetCssomSheetWrapper(ctx, state);
    }

    private static bool CssSheetListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        if (CssomSheetListHolderOf(obj) is not { } holder) return false;
        var prop = FromName(name);
        if (prop == "length") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)holder.Bindings.CollectDocumentSheets(holder.Doc).Count;
    }

    private static IntPtr CssSheetListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetListHolderOf(obj) is not { } holder) return IntPtr.Zero;
        var sheets = holder.Bindings.CollectDocumentSheets(holder.Doc);
        var prop = FromName(name);
        if (prop == "length") return JSValueMakeNumber(ctx, sheets.Count);
        if (IsCanonicalIndex(prop, out var index) && index < (uint)sheets.Count)
            return holder.Bindings.GetCssomSheetWrapper(ctx, sheets[(int)index]);
        return IntPtr.Zero;
    }

    private static IntPtr CallCssSheetListItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetListHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeNull(ctx);
        var sheets = holder.Bindings.CollectDocumentSheets(holder.Doc);
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        return (uint)index < (uint)sheets.Count ? holder.Bindings.GetCssomSheetWrapper(ctx, sheets[index]) : JSValueMakeNull(ctx);
    }

    // WebIDL unsigned long conversion for rule indices
    // (fractional truncation, NaN/Infinity/negative/out-of-range
    // rejected): the caller raises IndexSizeError on false.
    private static uint CssomRuleIndex(IntPtr ctx, IntPtr value, out bool ok)
    {
        var number = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(number) || double.IsInfinity(number) || number < 0 || number > uint.MaxValue) { ok = false; return 0; }
        ok = true;
        return (uint)number;
    }

    // The unparsed remainder of an insertRule/appendRule candidate
    // must be blank (comments aside): trailing garbage rejects.
    private static bool CssomTailBlank(string text, int end)
    {
        var clean = CssomStripComments(text);
        if (end > clean.Length) return false;
        for (int i = end; i < clean.Length; i++)
            if (!CssomIsWs(clean[i])) return false;
        return true;
    }

    // Parses one rule for insertion: exactly one rule, nothing
    // after it. Null with a SyntaxError when the candidate does
    // not parse to a single rule.
    private static CssomRule? CssomParseSingleRule(IntPtr ctx, string text, CssomRule? parent, bool keyframes, bool keepImports, out IntPtr error)
    {
        error = IntPtr.Zero;
        var parsed = ParseCssomRulesCore(text, parent, keyframes, keepImports, out int end);
        if (parsed.Count != 1 || !CssomTailBlank(text, end))
        {
            error = MakeCssomDOMException(ctx, "SyntaxError", "The rule text did not parse to a single rule.");
            return null;
        }
        return parsed[0];
    }

    private static IntPtr CallCssInsertRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(thisObject) is not { } state)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'insertRule' on 'CSSStyleSheet': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        // The index is optional (measured: a one-argument insert
        // prepends).
        uint index = 0;
        if (count >= 2)
        {
            index = CssomRuleIndex(ctx, ReadArg(arguments, 1), out bool indexOk);
            if (!indexOk || index > (uint)state.Rules.Count)
            { exception = MakeCssomDOMException(ctx, "IndexSizeError", "The index is out of range."); return JSValueMakeUndefined(ctx); }
        }
        var rule = CssomParseSingleRule(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), null, keyframes: false, keepImports: !state.Constructed, out var parseError);
        if (rule is null) { exception = parseError; return JSValueMakeUndefined(ctx); }
        if (rule.Kind == CssomRuleKind.Import && state.Rules.Any(r => r.Kind is not (CssomRuleKind.Import or CssomRuleKind.Namespace)))
        { exception = MakeCssomDOMException(ctx, "HierarchyRequestError", "An @import rule must precede all other rules except @charset and @layer statements."); return JSValueMakeUndefined(ctx); }
        rule.Parent = null;
        state.Rules.Insert((int)index, rule);
        state.Bindings.FixupCssomImports(state);
        state.Bindings.NoteDocumentSheetMutation(state);
        return JSValueMakeNumber(ctx, index);
    }

    private static IntPtr CallCssDeleteRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(thisObject) is not { } state)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'deleteRule' on 'CSSStyleSheet': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        var index = CssomRuleIndex(ctx, ReadArg(arguments, 0), out bool indexOk);
        if (!indexOk || index >= (uint)state.Rules.Count)
        { exception = MakeCssomDOMException(ctx, "IndexSizeError", "The index is out of range."); return JSValueMakeUndefined(ctx); }
        var removed = state.Rules[(int)index];
        state.Rules.RemoveAt((int)index);
        removed.Parent = null;
        state.Bindings.NoteDocumentSheetMutation(state);
        return JSValueMakeUndefined(ctx);
    }

    private static bool CssomIsGroupingKind(CssomRuleKind kind) => kind is CssomRuleKind.Media or CssomRuleKind.Supports or CssomRuleKind.Container or CssomRuleKind.Scope or CssomRuleKind.LayerBlock;

    private static IntPtr CallGroupingInsertRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(thisObject) is not { } holder || !CssomIsGroupingKind(holder.Rule.Kind))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'insertRule' on 'CSSGroupingRule': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        // The index is optional (measured: a one-argument insert
        // prepends).
        uint index = 0;
        if (count >= 2)
        {
            index = CssomRuleIndex(ctx, ReadArg(arguments, 1), out bool indexOk);
            if (!indexOk || index > (uint)holder.Rule.Children.Count)
            { exception = MakeCssomDOMException(ctx, "IndexSizeError", "The index is out of range."); return JSValueMakeUndefined(ctx); }
        }
        var rule = CssomParseSingleRule(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), holder.Rule, keyframes: false, keepImports: false, out var parseError);
        if (rule is null) { exception = parseError; return JSValueMakeUndefined(ctx); }
        if (rule.Kind == CssomRuleKind.Import)
        { exception = MakeCssomDOMException(ctx, "HierarchyRequestError", "An @import rule cannot be inserted into a grouping rule."); return JSValueMakeUndefined(ctx); }
        holder.Rule.Children.Insert((int)index, rule);
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return JSValueMakeNumber(ctx, index);
    }

    private static IntPtr CallGroupingDeleteRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(thisObject) is not { } holder || !CssomIsGroupingKind(holder.Rule.Kind))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'deleteRule' on 'CSSGroupingRule': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        var index = CssomRuleIndex(ctx, ReadArg(arguments, 0), out bool indexOk);
        if (!indexOk || index >= (uint)holder.Rule.Children.Count)
        { exception = MakeCssomDOMException(ctx, "IndexSizeError", "The index is out of range."); return JSValueMakeUndefined(ctx); }
        var removed = holder.Rule.Children[(int)index];
        holder.Rule.Children.RemoveAt((int)index);
        removed.Parent = null;
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallKeyframesAppendRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(thisObject) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'appendRule' on 'CSSKeyframesRule': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        // Invalid input is silently ignored (no throw, no
        // append): anything but exactly one keyframe rule with a
        // blank tail.
        var text = ToManagedString(ctx, ReadArg(arguments, 0));
        var parsed = ParseCssomRulesCore(text, holder.Rule, keyframes: true, keepImports: false, out int end);
        if (parsed.Count != 1 || parsed[0].Kind != CssomRuleKind.Keyframe || !CssomTailBlank(text, end)) return JSValueMakeUndefined(ctx);
        holder.Rule.Children.Add(parsed[0]);
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return JSValueMakeUndefined(ctx);
    }

    private static string CssomNormalizeKey(string key)
    {
        var slot = key.Trim().ToLowerInvariant();
        return slot is "from" ? "0%" : slot is "to" ? "100%" : slot;
    }

    private static IntPtr CallKeyframesFindRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(thisObject) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'findRule' on 'CSSKeyframesRule': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        var key = CssomNormalizeKey(ToManagedString(ctx, ReadArg(arguments, 0)));
        // The last matching rule wins (measured).
        for (int i = holder.Rule.Children.Count - 1; i >= 0; i--)
        {
            var child = holder.Rule.Children[i];
            if (child.Kind == CssomRuleKind.Keyframe && NormalizeCssomKeyframeSelector(child.Prelude) == key)
                return holder.Sheet.Bindings.GetCssomRuleWrapper(ctx, holder.Sheet, child);
        }
        return JSValueMakeNull(ctx);
    }

    private static IntPtr CallKeyframesDeleteRule(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(thisObject) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'deleteRule' on 'CSSKeyframesRule': 1 argument required, but only 0 present."); return JSValueMakeUndefined(ctx); }
        var key = CssomNormalizeKey(ToManagedString(ctx, ReadArg(arguments, 0)));
        for (int i = 0; i < holder.Rule.Children.Count; i++)
        {
            if (holder.Rule.Children[i].Kind == CssomRuleKind.Keyframe && NormalizeCssomKeyframeSelector(holder.Rule.Children[i].Prelude) == key)
            {
                var removed = holder.Rule.Children[i];
                holder.Rule.Children.RemoveAt(i);
                removed.Parent = null;
                holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
                break;
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRuleChildrenCssRules(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (holder.Rule.Kind != CssomRuleKind.Keyframes && !CssomIsGroupingKind(holder.Rule.Kind)) return JSValueMakeUndefined(ctx);
        if (!holder.Sheet.ChildListWrappers.TryGetValue(holder.Rule, out var cached))
        {
            cached = JSObjectMake(ctx, holder.Sheet.Bindings.cssChildRuleListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomChildListHolder(holder.Sheet, holder.Rule))));
            JSValueProtect(ctx, cached);
            holder.Sheet.ChildListWrappers[holder.Rule] = cached;
        }
        return cached;
    }

    private static bool CssChildListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        if (CssomChildListHolderOf(obj) is not { } holder) return false;
        var prop = FromName(name);
        if (prop == "length") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)holder.Parent.Children.Count;
    }

    private static IntPtr CssChildListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomChildListHolderOf(obj) is not { } holder) return IntPtr.Zero;
        var prop = FromName(name);
        if (prop == "length") return JSValueMakeNumber(ctx, holder.Parent.Children.Count);
        if (IsCanonicalIndex(prop, out var index) && index < (uint)holder.Parent.Children.Count)
            return holder.Sheet.Bindings.GetCssomRuleWrapper(ctx, holder.Sheet, holder.Parent.Children[(int)index]);
        return IntPtr.Zero;
    }

    private static IntPtr CallCssChildListItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomChildListHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeNull(ctx);
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        return (uint)index < (uint)holder.Parent.Children.Count
            ? holder.Sheet.Bindings.GetCssomRuleWrapper(ctx, holder.Sheet, holder.Parent.Children[index])
            : JSValueMakeNull(ctx);
    }

    private static bool KeyframesRuleHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes) return false;
        var prop = FromName(name);
        if (prop == "length") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)holder.Rule.Children.Count;
    }

    private static IntPtr KeyframesRuleGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes) return IntPtr.Zero;
        var prop = FromName(name);
        if (prop == "length") return JSValueMakeNumber(ctx, holder.Rule.Children.Count);
        if (IsCanonicalIndex(prop, out var index) && index < (uint)holder.Rule.Children.Count)
            return holder.Sheet.Bindings.GetCssomRuleWrapper(ctx, holder.Sheet, holder.Rule.Children[(int)index]);
        return IntPtr.Zero;
    }

    private static IntPtr GetStyleRuleSelector(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Style)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, NormalizeCssomSelector(holder.Rule.Prelude));
    }

    private static bool SetStyleRuleSelector(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Style)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        // An invalid selector is silently ignored (measured:
        // the lane's invalid sets change nothing and throw
        // nothing).
        var text = ToManagedString(ctx, value);
        try { BrowserSelector.ParseList(text); }
        catch { return true; }
        holder.Rule.Prelude = NormalizeCssomSelector(text);
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return true;
    }

    private static IntPtr GetKeyframeKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframe)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, NormalizeCssomKeyframeSelector(holder.Rule.Prelude));
    }

    // Normalizes one keyframe selector list: from/to fold (ASCII
    // case-insensitive) and every percentage parses as a number
    // and re-serializes canonically (".5%" -> "0.5%", "1e1%" ->
    // "10%", "100.0%" -> "100%"). Unparseable slots are kept
    // verbatim (the getter never throws).
    private static string NormalizeCssomKeyframeSelector(string prelude)
    {
        var parts = new List<string>();
        foreach (var part in CssomSplitTopLevel(prelude, ','))
        {
            var slot = CssomCollapseWs(part.Trim()).ToLowerInvariant();
            if (slot is "from") parts.Add("0%");
            else if (slot is "to") parts.Add("100%");
            else if (slot.EndsWith('%') && double.TryParse(slot[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                parts.Add(CssomFormatKeyPercent(v));
            else parts.Add(slot);
        }
        return string.Join(", ", parts);
    }

    private static string CssomFormatKeyPercent(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return v.ToString(CultureInfo.InvariantCulture) + "%";
        if (v == Math.Truncate(v) && Math.Abs(v) < 1e15) return ((long)v).ToString(CultureInfo.InvariantCulture) + "%";
        return v.ToString("G", CultureInfo.InvariantCulture) + "%";
    }

    // Validates a keyText assignment: a non-empty comma list of
    // from/to (any case) or in-range percentages. Null when the
    // value does not parse (the setter throws SyntaxError).
    // The keyframes-name shape shared by the parse and the
    // name setter: a plain custom-ident drops its quotes,
    // reserved names (CSS-wide keywords plus the measured
    // none/default) keep them.
    private static bool CssomIsQuotedName(string name, out string bare)
    {
        bare = name;
        var lower = name.ToLowerInvariant();
        return IsCssomLayerName(name)
            && lower is not ("initial" or "inherit" or "unset" or "revert" or "revert-layer" or "none" or "default");
    }

    private static string CssomNormalizeKeyframesName(string prelude)
    {
        var name = CssomUnquoteName(prelude);
        return name != prelude.Trim() && CssomIsQuotedName(name, out _)
            ? name
            : prelude;
    }

    private static string? CssomValidateKeyText(string value)
    {
        var parts = new List<string>();
        foreach (var part in CssomSplitTopLevel(value, ','))
        {
            var slot = CssomCollapseWs(part.Trim()).ToLowerInvariant();
            if (slot is "from") parts.Add("0%");
            else if (slot is "to") parts.Add("100%");
            else if (slot.Length == 0) return null;
            else if (slot.EndsWith('%') && double.TryParse(slot[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 && v <= 100)
                parts.Add(CssomFormatKeyPercent(v));
            else return null;
        }
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static bool SetKeyframeKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframe)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        var normalized = CssomValidateKeyText(ToManagedString(ctx, value));
        if (normalized is null)
        { exception = MakeCssomDOMException(ctx, "SyntaxError", "The keyText did not parse."); return false; }
        holder.Rule.Prelude = normalized;
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return true;
    }

    private static string CssomUnquoteName(string prelude)
    {
        var name = prelude.Trim();
        if (name.Length >= 2 && (name[0] == '"' || name[0] == '\'') && name[^1] == name[0])
            return name[1..^1].Replace("\\" + name[0], name[0].ToString());
        return name;
    }

    private static IntPtr GetKeyframesName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, CssomUnquoteName(holder.Rule.Prelude));
    }

    private static bool SetKeyframesName(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframes)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        var name = ToManagedString(ctx, value).Trim();
        holder.Rule.Prelude = CssomIsQuotedName(name, out _)
            ? name
            : "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return true;
    }

    private static IntPtr GetImportHref(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Import)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, holder.Rule.ImportHref);
    }

    private static IntPtr GetImportLayerName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Import)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (holder.Rule.ImportLayer is null) return JSValueMakeNull(ctx);
        return MakeString(ctx, holder.Rule.ImportLayer);
    }

    private static IntPtr GetImportMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Import || holder.Rule.ImportSheet is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return holder.Sheet.Bindings.GetCssomMediaWrapper(ctx, holder.Rule.ImportSheet);
    }

    private static IntPtr GetImportSheet(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Import || holder.Rule.ImportSheet is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return holder.Sheet.Bindings.GetCssomSheetWrapper(ctx, holder.Rule.ImportSheet);
    }

    private static IntPtr GetContainerName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Container)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, holder.Rule.ContainerName);
    }

    private static IntPtr GetContainerQuery(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Container)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var query = holder.Rule.Prelude;
        if (holder.Rule.ContainerName.Length > 0 && query.StartsWith(holder.Rule.ContainerName, StringComparison.Ordinal))
            query = query[holder.Rule.ContainerName.Length..].TrimStart();
        return MakeString(ctx, query);
    }

    private static IntPtr GetContainerCondition(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Container)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, holder.Rule.Prelude);
    }

    // Splits an @namespace prelude into its optional prefix
    // and URI: `url(...)` (or a bare string) is the default
    // namespace; otherwise the first token is the prefix.
    private static void CssomSplitNamespace(string prelude, out string? prefix, out string uri)
    {
        prefix = null;
        uri = "";
        var rest = prelude.Trim();
        if (rest.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var (content, _) = CssomExtractCall(rest, 0);
            uri = CssomUnquote(content.Trim());
            return;
        }
        if (rest.Length > 0 && (rest[0] == '"' || rest[0] == '\''))
        {
            uri = CssomUnquote(rest);
            return;
        }
        int i = 0;
        while (i < rest.Length && !CssomIsWs(rest[i])) i++;
        prefix = rest[..i];
        rest = rest[i..].Trim();
        if (rest.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var (content, _) = CssomExtractCall(rest, 0);
            uri = CssomUnquote(content.Trim());
        }
        else uri = CssomUnquote(rest);
    }

    private static IntPtr GetNamespacePrefix(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Namespace)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        CssomSplitNamespace(holder.Rule.Prelude, out var prefix, out _);
        // The default namespace answers "" (measured), not null.
        return MakeString(ctx, prefix ?? "");
    }

    private static IntPtr GetNamespaceUri(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Namespace)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        CssomSplitNamespace(holder.Rule.Prelude, out _, out var uri);
        return MakeString(ctx, uri);
    }

    private static IntPtr GetConditionCondition(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder
            || (holder.Rule.Kind != CssomRuleKind.Media && holder.Rule.Kind != CssomRuleKind.Supports))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, holder.Rule.Kind == CssomRuleKind.Media ? holder.Rule.Prelude : CssomCollapseWs(holder.Rule.Prelude));
    }

    private static IntPtr GetFontFamily(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.FontFeatureValues)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, holder.Rule.FontFamily);
    }

    private static bool SetFontFamily(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.FontFeatureValues)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        var family = ToManagedString(ctx, value);
        if (family.Trim().Length == 0)
        { exception = MakeCssomDOMException(ctx, "SyntaxError", "The font family name is empty."); return false; }
        holder.Rule.FontFamily = family;
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return true;
    }

    private static CssomFontMapHolder? CssomFontMapHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomFontMapHolder;
    }

    // One callback serves the six map attributes: the accessed
    // property name selects the map kind.
    private static IntPtr GetFontMapByKind(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.FontFeatureValues)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var kind = CssomFontMapKinds.FirstOrDefault(k => k.Equals(FromName(propertyName), StringComparison.Ordinal));
        if (kind is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var bindings = holder.Sheet.Bindings;
        if (!holder.Sheet.FontMapWrappers.TryGetValue((holder.Rule, kind), out var cached))
        {
            cached = JSObjectMake(ctx, bindings.cssFontFeatureValuesMapClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomFontMapHolder(holder.Sheet, holder.Rule, kind))));
            JSValueProtect(ctx, cached);
            holder.Sheet.FontMapWrappers[(holder.Rule, kind)] = cached;
        }
        return cached;
    }

    private static List<(string Name, List<int> Values)> CssomFontMapEntries(CssomFontMapHolder holder)
    {
        if (!holder.Rule.FontMaps.TryGetValue(holder.Map, out var entries))
        {
            entries = [];
            holder.Rule.FontMaps[holder.Map] = entries;
        }
        return entries;
    }

    private static IntPtr GetFontMapSize(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomFontMapHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNumber(ctx, CssomFontMapEntries(holder).Count);
    }

    private static IntPtr MakeNumberArray(IntPtr ctx, List<int> values)
    {
        var items = values.Select(v => JSValueMakeNumber(ctx, v)).ToArray();
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(items.Length, 1));
        try
        {
            for (var i = 0; i < items.Length; i++) Marshal.WriteIntPtr(buffer, i * IntPtr.Size, items[i]);
            var array = JSObjectMakeArray(ctx, (nuint)items.Length, buffer, out _);
            return array == IntPtr.Zero ? JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _) : array;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static IntPtr CallFontMapGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomFontMapHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        foreach (var entry in CssomFontMapEntries(holder))
            if (entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return MakeNumberArray(ctx, entry.Values);
        return JSValueMakeNull(ctx);
    }

    private static List<int> CssomFontMapValues(IntPtr ctx, IntPtr value)
    {
        var values = new List<int>();
        if (JSValueIsNumber(ctx, value)) { values.Add((int)JSValueToNumber(ctx, value, out _)); return values; }
        var lengthObj = GetNamedProp(ctx, value, "length");
        if (lengthObj == IntPtr.Zero) return values;
        var length = (int)JSValueToNumber(ctx, lengthObj, out _);
        for (int i = 0; i < length && i < 1024; i++)
        {
            var item = JSObjectGetPropertyAtIndex(ctx, value, (uint)i, out _);
            if (item != IntPtr.Zero) values.Add((int)JSValueToNumber(ctx, item, out _));
        }
        return values;
    }

    private static IntPtr CallFontMapSet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomFontMapHolderOf(thisObject) is not { } holder)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 2)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'set' on 'CSSFontFeatureValuesMap': 2 arguments required."); return JSValueMakeUndefined(ctx); }
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var values = CssomFontMapValues(ctx, ReadArg(arguments, 1));
        var entries = CssomFontMapEntries(holder);
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                entries[i] = (entries[i].Name, values);
                holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
                return JSValueMakeUndefined(ctx);
            }
        }
        entries.Add((name, values));
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFontMapDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomFontMapHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var entries = CssomFontMapEntries(holder);
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                entries.RemoveAt(i);
                holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
                return JSValueMakeBoolean(ctx, true);
            }
        }
        return JSValueMakeBoolean(ctx, false);
    }

    private static IntPtr CallFontMapHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomFontMapHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        foreach (var entry in CssomFontMapEntries(holder))
            if (entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, false);
    }

    private static CssomRuleDeclarationHolder? CssomRuleDeclarationHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as CssomRuleDeclarationHolder;
    }

    private static IntPtr GetRuleStyle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframe)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var bindings = holder.Sheet.Bindings;
        if (!holder.Sheet.RuleStyleWrappers.TryGetValue(holder.Rule, out var cached))
        {
            cached = JSObjectMake(ctx, bindings.cssRuleStyleClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomRuleDeclarationHolder(holder.Sheet, holder.Rule))));
            JSValueProtect(ctx, cached);
            holder.Sheet.RuleStyleWrappers[holder.Rule] = cached;
        }
        return cached;
    }

    private static string CssomRuleStyleKebab(string name) => CamelToKebab(name);

    private static bool SetRuleStyleForward(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder || holder.Rule.Kind != CssomRuleKind.Keyframe)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        var bindings = holder.Sheet.Bindings;
        if (!holder.Sheet.RuleStyleWrappers.TryGetValue(holder.Rule, out var styleObject))
        {
            styleObject = JSObjectMake(ctx, bindings.cssRuleStyleClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomRuleDeclarationHolder(holder.Sheet, holder.Rule))));
            JSValueProtect(ctx, styleObject);
            holder.Sheet.RuleStyleWrappers[holder.Rule] = styleObject;
        }
        return SetRuleStyleText(ctx, styleObject, propertyName, value, out exception);
    }

    private static IntPtr GetRuleStyleText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, SerializeCssomDeclarations(holder.Rule.Declarations));
    }

    private static bool SetRuleStyleText(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        holder.Rule.Declarations = [.. CssStylesheet.ParseDeclarations(ToManagedString(ctx, value))];
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return true;
    }

    private static IntPtr GetRuleStyleLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNumber(ctx, holder.Rule.Declarations.Count);
    }

    private static IntPtr GetRuleStyleParent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return holder.Sheet.Bindings.GetCssomRuleWrapper(ctx, holder.Sheet, holder.Rule);
    }

    private static bool RuleStyleHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) return false;
        var prop = FromName(name);
        if (prop is "cssText" or "length" or "parentRule") return true;
        if (IsCanonicalIndex(prop, out var index)) return index < (uint)holder.Rule.Declarations.Count;
        return true;
    }

    private static IntPtr RuleStyleGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) return IntPtr.Zero;
        var prop = FromName(name);
        if (prop is "cssText" or "length" or "parentRule") return IntPtr.Zero;
        if (prop is "setProperty" or "getPropertyValue" or "getPropertyPriority" or "removeProperty" or "item") return IntPtr.Zero;
        if (IsCanonicalIndex(prop, out var index) && index < (uint)holder.Rule.Declarations.Count)
            return MakeString(ctx, holder.Rule.Declarations[(int)index].Property);
        var kebab = CssomRuleStyleKebab(prop);
        foreach (var declaration in holder.Rule.Declarations)
            if (declaration.Property.Equals(kebab, StringComparison.OrdinalIgnoreCase))
                return MakeString(ctx, declaration.Value);
        return MakeString(ctx, "");
    }

    private static bool RuleStyleSetProperty(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(obj) is not { } holder) return false;
        var prop = FromName(name);
        if (prop is "setProperty" or "getPropertyValue" or "getPropertyPriority" or "removeProperty" or "item" or "length" or "parentRule") return false;
        if (prop == "cssText")
        {
            holder.Rule.Declarations = [.. CssStylesheet.ParseDeclarations(ToManagedString(ctx, value))];
            holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
            return true;
        }
        CssomRuleStyleSet(holder, CssomRuleStyleKebab(prop), ToManagedString(ctx, value), "");
        return true;
    }

    private static void CssomRuleStyleSet(CssomRuleDeclarationHolder holder, string kebab, string value, string priority)
    {
        var important = priority.Equals("important", StringComparison.OrdinalIgnoreCase);
        for (int i = 0; i < holder.Rule.Declarations.Count; i++)
        {
            if (holder.Rule.Declarations[i].Property.Equals(kebab, StringComparison.OrdinalIgnoreCase))
            {
                if (value.Length == 0) holder.Rule.Declarations.RemoveAt(i);
                else holder.Rule.Declarations[i] = holder.Rule.Declarations[i] with { Value = value, Important = important };
                holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
                return;
            }
        }
        if (value.Length > 0)
        {
            holder.Rule.Declarations.Add(new CssDeclaration(kebab, value, important));
            holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        }
    }

    private static IntPtr CallRuleStyleSetProperty(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(thisObject) is not { } holder)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        if (count < 2)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Failed to execute 'setProperty' on 'CSSStyleDeclaration': 2 arguments required."); return JSValueMakeUndefined(ctx); }
        var priority = count >= 3 ? ToManagedString(ctx, ReadArg(arguments, 2)) : "";
        CssomRuleStyleSet(holder, ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant(), ToManagedString(ctx, ReadArg(arguments, 1)), priority);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRuleStyleGetPropertyValue(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(thisObject) is not { } holder || count < 1) return MakeString(ctx, "");
        var kebab = ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant();
        foreach (var declaration in holder.Rule.Declarations)
            if (declaration.Property.Equals(kebab, StringComparison.OrdinalIgnoreCase))
                return MakeString(ctx, declaration.Value);
        return MakeString(ctx, "");
    }

    private static IntPtr CallRuleStyleGetPropertyPriority(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(thisObject) is not { } holder || count < 1) return MakeString(ctx, "");
        var kebab = ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant();
        foreach (var declaration in holder.Rule.Declarations)
            if (declaration.Property.Equals(kebab, StringComparison.OrdinalIgnoreCase))
                return MakeString(ctx, declaration.Important ? "important" : "");
        return MakeString(ctx, "");
    }

    private static IntPtr CallRuleStyleRemoveProperty(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(thisObject) is not { } holder || count < 1) return MakeString(ctx, "");
        var kebab = ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant();
        for (int i = 0; i < holder.Rule.Declarations.Count; i++)
        {
            if (holder.Rule.Declarations[i].Property.Equals(kebab, StringComparison.OrdinalIgnoreCase))
            {
                var old = holder.Rule.Declarations[i].Value;
                holder.Rule.Declarations.RemoveAt(i);
                holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
                return MakeString(ctx, old);
            }
        }
        return MakeString(ctx, "");
    }

    private static IntPtr CallRuleStyleItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleDeclarationHolderOf(thisObject) is not { } holder || count < 1) return MakeString(ctx, "");
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        return (uint)index < (uint)holder.Rule.Declarations.Count ? MakeString(ctx, holder.Rule.Declarations[index].Property) : MakeString(ctx, "");
    }

    private static IntPtr CallFontMapClear(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomFontMapHolderOf(thisObject) is not { } holder)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        CssomFontMapEntries(holder).Clear();
        holder.Sheet.Bindings.NoteDocumentSheetMutation(holder.Sheet);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRuleType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleHolderOf(obj) is not { } holder) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNumber(ctx, CssomRuleType(holder.Rule.Kind));
    }

    private static bool CssRuleListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        if (CssomRuleListHolderOf(obj)?.Sheet is not { } state) return false;
        var prop = FromName(name);
        // length and the supported indices are own properties served by
        // CssRuleListGetProperty; item() rides the static function table
        // through the prototype, so it is not claimed here (claiming a
        // name the getter cannot serve trips the build's has/get
        // consistency check).
        if (prop == "length") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)state.Rules.Count;
    }

    private static IntPtr CssRuleListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleListHolderOf(obj)?.Sheet is not { } state) return IntPtr.Zero;
        var prop = FromName(name);
        if (prop == "length") return JSValueMakeNumber(ctx, state.Rules.Count);
        if (IsCanonicalIndex(prop, out var index) && index < (uint)state.Rules.Count)
            return state.Bindings.GetCssomRuleWrapper(ctx, state, state.Rules[(int)index]);
        return IntPtr.Zero;
    }

    private static IntPtr CallCssRuleListItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomRuleListHolderOf(thisObject)?.Sheet is not { } state || count < 1) return JSValueMakeNull(ctx);
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        return (uint)index < (uint)state.Rules.Count ? state.Bindings.GetCssomRuleWrapper(ctx, state, state.Rules[index]) : JSValueMakeNull(ctx);
    }

    private static bool CssMediaListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        if (CssomMediaListHolderOf(obj)?.Sheet is not { } state) return false;
        var prop = FromName(name);
        // length, mediaText and the supported indices are own properties
        // served by CssMediaListGetProperty; item() rides the static
        // function table through the prototype (see the rule-list note).
        if (prop is "length" or "mediaText") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)state.MediaQueries.Count;
    }

    private static IntPtr CssMediaListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomMediaListHolderOf(obj)?.Sheet is not { } state) return IntPtr.Zero;
        var prop = FromName(name);
        if (prop == "length") return JSValueMakeNumber(ctx, state.MediaQueries.Count);
        if (prop == "mediaText") return MakeString(ctx, string.Join(", ", state.MediaQueries));
        if (IsCanonicalIndex(prop, out var index) && index < (uint)state.MediaQueries.Count)
            return MakeString(ctx, state.MediaQueries[(int)index]);
        return IntPtr.Zero;
    }

    private static bool CssMediaListSetProperty(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomMediaListHolderOf(obj)?.Sheet is not { } state) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        if (FromName(name) != "mediaText") return false;
        SetCssomMediaQueries(state, ToManagedString(ctx, value));
        // 8.2: a mediaText write on an adopted sheet can enter or
        // leave the cascade, so it invalidates like any adoption
        // change.
        state.Bindings.NotifyAdoptedChangedIfAdopted(state);
        return true;
    }

    private static IntPtr CallCssMediaListItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomMediaListHolderOf(thisObject)?.Sheet is not { } state || count < 1) return JSValueMakeNull(ctx);
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        return (uint)index < (uint)state.MediaQueries.Count ? MakeString(ctx, state.MediaQueries[index]) : JSValueMakeNull(ctx);
    }

    private IntPtr GetCssomRuleWrapper(IntPtr ctx, CssomSheetState state, CssomRule rule)
    {
        if (state.RuleWrappers.TryGetValue(rule, out var cached)) return cached;
        var cls = rule.Kind switch
        {
            CssomRuleKind.Style => cssStyleRuleClass,
            CssomRuleKind.Media => cssMediaRuleClass,
            CssomRuleKind.Supports => cssSupportsRuleClass,
            CssomRuleKind.FontFace => cssFontFaceRuleClass,
            CssomRuleKind.Page => cssPageRuleClass,
            CssomRuleKind.Keyframes => cssKeyframesRuleClass,
            CssomRuleKind.Keyframe => cssKeyframeRuleClass,
            CssomRuleKind.Import => cssImportRuleClass,
            CssomRuleKind.Container => cssContainerRuleClass,
            CssomRuleKind.LayerBlock => cssLayerBlockRuleClass,
            CssomRuleKind.LayerStatement => cssLayerStatementRuleClass,
            CssomRuleKind.Scope => cssScopeRuleClass,
            CssomRuleKind.CounterStyle => cssCounterStyleRuleClass,
            CssomRuleKind.FontFeatureValues => cssFontFeatureValuesRuleClass,
            _ => cssNamespaceRuleClass,
        };
        var obj = JSObjectMake(ctx, cls, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomRuleHolder(state, rule))));
        JSValueProtect(ctx, obj);
        state.RuleWrappers[rule] = obj;
        return obj;
    }

    private IntPtr GetCssomRuleListWrapper(IntPtr ctx, CssomSheetState state)
    {
        if (state.CssRulesWrapper != IntPtr.Zero) return state.CssRulesWrapper;
        var obj = JSObjectMake(ctx, cssRuleListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomRuleListHolder(state))));
        JSValueProtect(ctx, obj);
        state.CssRulesWrapper = obj;
        return obj;
    }

    private IntPtr GetCssomMediaWrapper(IntPtr ctx, CssomSheetState state)
    {
        if (state.MediaWrapper != IntPtr.Zero) return state.MediaWrapper;
        var obj = JSObjectMake(ctx, cssMediaListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new CssomMediaListHolder(state))));
        JSValueProtect(ctx, obj);
        state.MediaWrapper = obj;
        return obj;
    }

    // ---- adoptedStyleSheets (Stage 3 CSSOM lane, queue 8.2, section 275) ----

    private static bool AdoptedScopeOf(IntPtr obj, out DomBindings bindings, out string scopeKey, out string iface)
    {
        bindings = null!;
        scopeKey = "";
        iface = "Document";
        var target = SafeTargetOf(obj);
        if (target is null) return false;
        bindings = target.Bindings;
        var classification = bindings.Classify(target.Node);
        if (classification.IsShadowRoot) { scopeKey = "s:" + target.Node.Id; iface = "ShadowRoot"; return true; }
        if (classification.IsDocument) { scopeKey = "d"; iface = "Document"; return true; }
        return false;
    }

    private static IntPtr GetAdoptedStyleSheets(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (!AdoptedScopeOf(obj, out var bindings, out var scopeKey, out var iface))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return bindings.CallAdoptedGet(ctx, obj, scopeKey, iface, out exception);
    }

    private static bool SetAdoptedStyleSheets(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (!AdoptedScopeOf(obj, out var bindings, out var scopeKey, out var iface))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        return bindings.CallAdoptedSet(ctx, obj, scopeKey, iface, value, out exception);
    }

    private IntPtr CallAdoptedGet(IntPtr ctx, IntPtr receiver, string scopeKey, string iface, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var fn = GetGlobalPropStatic(ctx, "__nctAdoptedGet");
        if (fn == IntPtr.Zero || !JSValueIsObject(ctx, fn))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            // The glue takes the receiver as its first argument
            // (__nctAdoptedGet(receiver, scopeKey, iface)); passing
            // it only as thisObject left the string scope key in
            // that slot, and the glue's WeakMap rejected it.
            Marshal.WriteIntPtr(buffer, receiver);
            Marshal.WriteIntPtr(buffer + IntPtr.Size, MakeString(ctx, scopeKey));
            Marshal.WriteIntPtr(buffer + IntPtr.Size * 2, MakeString(ctx, iface));
            return JSObjectCallAsFunction(ctx, fn, receiver, 3, buffer, out exception);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private bool CallAdoptedSet(IntPtr ctx, IntPtr receiver, string scopeKey, string iface, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var fn = GetGlobalPropStatic(ctx, "__nctAdoptedSet");
        if (fn == IntPtr.Zero || !JSValueIsObject(ctx, fn))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return false; }
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 4);
        try
        {
            // Same marshalling rule as the getter: the glue is
            // __nctAdoptedSet(receiver, scopeKey, iface, value).
            Marshal.WriteIntPtr(buffer, receiver);
            Marshal.WriteIntPtr(buffer + IntPtr.Size, MakeString(ctx, scopeKey));
            Marshal.WriteIntPtr(buffer + IntPtr.Size * 2, MakeString(ctx, iface));
            Marshal.WriteIntPtr(buffer + IntPtr.Size * 3, value);
            JSObjectCallAsFunction(ctx, fn, receiver, 4, buffer, out exception);
            return exception == IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private bool TryAdoptedList(string scopeKey, out List<CssomSheetState> list)
    {
        if (scopeKey == "d") { list = adoptedDocumentSheets; return true; }
        if (scopeKey.StartsWith("s:", StringComparison.Ordinal))
        {
            var id = scopeKey[2..];
            if (!adoptedShadowSheets.TryGetValue(id, out var shadow)) { shadow = new(); adoptedShadowSheets[id] = shadow; }
            list = shadow;
            return true;
        }
        list = null!;
        return false;
    }

    private bool ValidateAdoptedValue(IntPtr ctx, IntPtr value, string iface, bool whole, out CssomSheetState? state, out IntPtr error)
    {
        state = null;
        error = IntPtr.Zero;
        var found = JSValueIsObject(ctx, value) ? CssomSheetOf(value) : null;
        if (found is null)
        {
            error = MakeNamedErrorStatic(ctx, "TypeError", whole
                ? "Failed to set the 'adoptedStyleSheets' property on '" + iface + "': Failed to convert value to 'CSSStyleSheet'."
                : "Failed to convert value to 'CSSStyleSheet'.");
            return false;
        }
        if (!found.Constructed)
        {
            error = MakeCssomDOMException(ctx, "NotAllowedError", whole
                ? "Failed to set the 'adoptedStyleSheets' property on '" + iface + "': Can't adopt non-constructed stylesheets."
                : "Can't adopt non-constructed stylesheets.");
            return false;
        }
        if (!ReferenceEquals(found.Bindings.document, document))
        {
            error = MakeCssomDOMException(ctx, "NotAllowedError", whole
                ? "Failed to set the 'adoptedStyleSheets' property on '" + iface + "': Sharing constructed stylesheets in multiple documents is not allowed."
                : "Sharing constructed stylesheets in multiple documents is not allowed.");
            return false;
        }
        state = found;
        return true;
    }

    private IntPtr AdoptedCheckValue(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 3)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var iface = ToManagedString(ctx, args[1]);
        var whole = JSValueToBoolean(ctx, args[2]);
        if (!ValidateAdoptedValue(ctx, args[0], iface, whole, out _, out var error)) exception = error;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr AdoptedCommitList(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 4 || !JSValueIsObject(ctx, args[1]))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var scopeKey = ToManagedString(ctx, args[0]);
        var arr = args[1];
        var iface = ToManagedString(ctx, args[2]);
        var whole = JSValueToBoolean(ctx, args[3]);
        var incoming = new List<CssomSheetState>();
        var lenVal = GetNamedProp(ctx, arr, "length");
        var len = (uint)Math.Max(0, JSValueToNumber(ctx, lenVal, out _));
        for (uint i = 0; i < len; i++)
        {
            var item = JSObjectGetPropertyAtIndex(ctx, arr, i, out _);
            if (!ValidateAdoptedValue(ctx, item, iface, whole, out var sheet, out var error))
            { exception = error; return JSValueMakeUndefined(ctx); }
            incoming.Add(sheet!);
        }
        if (!TryAdoptedList(scopeKey, out var list))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        list.Clear();
        list.AddRange(incoming);
        NotifyAdoptedChanged();
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr AdoptedSnapshotForScope(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        var scopeKey = ToManagedString(ctx, args[0]);
        if (!TryAdoptedList(scopeKey, out var list)) return MakeArray([]);
        var items = new IntPtr[list.Count];
        for (var i = 0; i < list.Count; i++) items[i] = list[i].Self;
        return MakeArray(items);
    }

    private void NotifyAdoptedChanged() => network?.AdoptedStyleSheetsChanged();

    private void NotifyAdoptedChangedIfAdopted(CssomSheetState state)
    {
        if (adoptedDocumentSheets.Contains(state)) { NotifyAdoptedChanged(); return; }
        foreach (var list in adoptedShadowSheets.Values)
            if (list.Contains(state)) { NotifyAdoptedChanged(); return; }
    }

    public List<AdoptedSheetData> SnapshotAdoptedDocumentSheets()
    {
        var result = new List<AdoptedSheetData>(adoptedDocumentSheets.Count);
        foreach (var sheet in adoptedDocumentSheets) result.Add(SnapshotAdoptedSheet(sheet));
        return result;
    }

    public Dictionary<string, List<AdoptedSheetData>> SnapshotAdoptedShadowSheets()
    {
        var result = new Dictionary<string, List<AdoptedSheetData>>(StringComparer.Ordinal);
        foreach (var (id, list) in adoptedShadowSheets)
        {
            var snapshot = new List<AdoptedSheetData>(list.Count);
            foreach (var sheet in list) snapshot.Add(SnapshotAdoptedSheet(sheet));
            result[id] = snapshot;
        }
        return result;
    }

    private static AdoptedSheetData SnapshotAdoptedSheet(CssomSheetState state) =>
        new(string.Join("\n", state.Rules.Select(SerializeCssomRule)), state.MediaQueries.ToArray(), state.Disabled);

    private void EvalAdoptedGlue()
    {
        var source = JSStringCreateWithUTF8CString(AdoptedGlueSource);
        try { JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _); }
        finally { JSStringRelease(source); }
    }

    /// <summary>Creates an interface constructor and its prototype.
    /// The constructor is a real JavaScript function, evaluated from
    /// a one-line source: JSObjectMakeConstructor objects report
    /// typeof "object" on this JavaScriptCore build (measured,
    /// Checks section 83), which fails the feature checks pages run
    /// first. Illegal interfaces throw from the function body; the
    /// event interfaces return the object a host bridge builds with
    /// the event class, which a constructor may do in place of
    /// its implicit this. Returns the prototype object.</summary>
    private IntPtr MakeInterface(string name, IntPtr parentPrototype, InterfaceKind kind)
    {
        var proto = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        if (parentPrototype != IntPtr.Zero) JSObjectSetPrototype(context, proto, parentPrototype);
        var ctor = EvaluateFunction(kind switch
        {
            InterfaceKind.Event => "(function Event(type, init) { return __nctConstructEvent(type, init, 'Event'); })",
            InterfaceKind.HtmlElement => "(function HTMLElement() { return __nctConstructHTMLElement(new.target); })",
            InterfaceKind.CustomEvent => "(function CustomEvent(type, init) { return __nctConstructEvent(type, init, 'CustomEvent'); })",
            InterfaceKind.UIEvent => "(function UIEvent(type, init) { return __nctConstructEvent(type, init, 'UIEvent'); })",
            InterfaceKind.MouseEvent => "(function MouseEvent(type, init) { return __nctConstructEvent(type, init, 'MouseEvent'); })",
            InterfaceKind.PointerEvent => "(function PointerEvent(type, init) { return __nctConstructEvent(type, init, 'PointerEvent'); })",
            InterfaceKind.KeyboardEvent => "(function KeyboardEvent(type, init) { return __nctConstructEvent(type, init, 'KeyboardEvent'); })",
            InterfaceKind.FocusEvent => "(function FocusEvent(type, init) { return __nctConstructEvent(type, init, 'FocusEvent'); })",
            InterfaceKind.ErrorEvent => "(function ErrorEvent(type, init) { return __nctConstructEvent(type, init, 'ErrorEvent'); })",
            InterfaceKind.WheelEvent => "(function WheelEvent(type, init) { return __nctConstructEvent(type, init, 'WheelEvent'); })",
            InterfaceKind.InputEvent => "(function InputEvent(type, init) { return __nctConstructEvent(type, init, 'InputEvent'); })",
            InterfaceKind.CompositionEvent => "(function CompositionEvent(type, init) { return __nctConstructEvent(type, init, 'CompositionEvent'); })",
            InterfaceKind.MediaQueryListEvent => "(function MediaQueryListEvent(type, init) { return __nctConstructEvent(type, init, 'MediaQueryListEvent'); })",
            InterfaceKind.StorageEvent => "(function StorageEvent(type, init) { return __nctConstructEvent(type, init, 'StorageEvent'); })",
            InterfaceKind.MessageEvent => "(function MessageEvent(type, init) { return __nctConstructEvent(type, init, 'MessageEvent'); })",
            InterfaceKind.PromiseRejectionEvent => "(function PromiseRejectionEvent(type, init) { if (!init || (typeof init !== 'object' && typeof init !== 'function') || !('promise' in init) || !('reason' in init)) throw new TypeError('PromiseRejectionEvent constructor: an init dict with promise and reason members is required.'); if (init.promise === null || (typeof init.promise !== 'object' && typeof init.promise !== 'function')) throw new TypeError('PromiseRejectionEvent constructor: the promise member must be an object.'); return __nctConstructPromiseRejectionEvent(type, init); })",
            InterfaceKind.AnimationEvent => "(function AnimationEvent(type, init) { return __nctConstructEvent(type, init, 'AnimationEvent'); })",
            InterfaceKind.TransitionEvent => "(function TransitionEvent(type, init) { return __nctConstructEvent(type, init, 'TransitionEvent'); })",
            InterfaceKind.DOMException => "(function DOMException(message, name) { if (!new.target) throw new TypeError('DOMException constructor: use new.'); var codes = {IndexSizeError:1,DOMStringSizeError:2,HierarchyRequestError:3,WrongDocumentError:4,InvalidCharacterError:5,NoDataAllowedError:6,NoModificationAllowedError:7,NotFoundError:8,NotSupportedError:9,InUseAttributeError:10,InvalidStateError:11,SyntaxError:12,InvalidModificationError:13,NamespaceError:14,InvalidAccessError:15,ValidationError:16,TypeMismatchError:17,SecurityError:18,NetworkError:19,AbortError:20,URLMismatchError:21,QuotaExceededError:22,TimeoutError:23,InvalidNodeTypeError:24,DataCloneError:25}; var o = {}; Object.setPrototypeOf(o, DOMException.prototype); o.message = message === undefined ? '' : String(message); o.name = name === undefined ? 'Error' : String(name); o.code = codes[o.name] || 0; return o; })",
            InterfaceKind.Text => "(function Text(data) { return __nctConstructText(data); })",
            InterfaceKind.Comment => "(function Comment(data) { return __nctConstructComment(data); })",
            InterfaceKind.CssStyleSheet => "(function CSSStyleSheet() { if (!new.target) throw new TypeError('CSSStyleSheet constructor: use new.'); var options = arguments.length > 0 ? arguments[0] : undefined; if (options !== undefined && options !== null && typeof options !== 'object' && typeof options !== 'function') throw new TypeError(\"Failed to construct 'CSSStyleSheet': The provided value is not of type 'CSSStyleSheetInit'.\"); return __nctConstructCssStyleSheet(options); })",
            InterfaceKind.MediaVideo => "(function HTMLVideoElement() { return __nctConstructMediaElement('video', new.target); })",
            InterfaceKind.MediaAudio => "(function HTMLAudioElement() { return __nctConstructMediaElement('audio', new.target); })",
            InterfaceKind.MediaSourceCtor => "(function MediaSource() { return __nctConstructMediaSource(); })",
            InterfaceKind.TrackEventCtor => "(function TrackEvent(type, init) { return __nctConstructTrackEvent(type, init); })",
            _ => $"(function {name}() {{ throw new TypeError('Illegal constructor'); }})",
        });
        interfaceNames[ctor] = name;
        // G3: the Event phase constants (DOM: NONE 0,
        // CAPTURING_PHASE 1, AT_TARGET 2, BUBBLING_PHASE 3).
        if (kind == InterfaceKind.Event)
        {
            SetProp(ctor, "NONE", JSValueMakeNumber(context, 0));
            SetProp(ctor, "CAPTURING_PHASE", JSValueMakeNumber(context, 1));
            SetProp(ctor, "AT_TARGET", JSValueMakeNumber(context, 2));
            SetProp(ctor, "BUBBLING_PHASE", JSValueMakeNumber(context, 3));
        }
        SetProp(ctor, "prototype", proto);
        SetProp(proto, "constructor", ctor);
        SetGlobal(name, ctor);
        InstallHasInstance(name);
        return proto;
    }

    private IntPtr EvaluateFunction(string sourceText)
    {
        var source = JSStringCreateWithUTF8CString(sourceText);
        try
        {
            var fn = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _);
            if (fn != IntPtr.Zero) JSValueProtect(context, fn);
            return fn;
        }
        finally { JSStringRelease(source); }
    }

    /// <summary>The host half of the Event/CustomEvent constructors:
    /// builds the event object with the event class from the
    /// (type, init, custom) arguments the JS constructor forwards.</summary>
    private IntPtr ConstructEventFromHost(IntPtr ctx, IntPtr[] args)
    {
        // The third argument is the interface kind tag the JS
        // constructor forwards ('Event', 'CustomEvent', 'UIEvent',
        // 'MouseEvent', ...). A boolean is still accepted for the
        // legacy call shape (true meant CustomEvent).
        var kind = "Event";
        if (args.Length >= 3)
            kind = JSValueIsBoolean(ctx, args[2])
                ? (JSValueToBoolean(ctx, args[2]) ? "CustomEvent" : "Event")
                : ToManagedString(ctx, args[2]);
        var state = new EventState { Type = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "", Bindings = this, IsCustom = kind == "CustomEvent", Kind = kind };
        var init = args.Length >= 2 && JSValueIsObject(ctx, args[1]) ? args[1] : IntPtr.Zero;
        if (init != IntPtr.Zero)
        {
            state.Bubbles = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "bubbles"));
            state.Cancelable = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "cancelable"));
            state.Composed = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "composed"));
            if (kind == "CustomEvent")
            {
                var given = GetNamedProp(ctx, init, "detail");
                // G6: a missing or undefined detail defaults to
                // null (the initCustomEvent default, same rule).
                state.Detail = given == IntPtr.Zero || JSValueIsUndefined(ctx, given) ? JSValueMakeNull(ctx) : given;
                JSValueProtect(ctx, state.Detail);
            }
            if (kind is "UIEvent" or "MouseEvent" or "PointerEvent" or "KeyboardEvent" or "FocusEvent" or "WheelEvent" or "InputEvent" or "CompositionEvent")
                state.DetailNumber = InitNumber(ctx, init, "detail", 0);
            if (kind is "MouseEvent" or "PointerEvent" or "WheelEvent")
            {
                state.ClientX = InitNumber(ctx, init, "clientX", 0);
                state.ClientY = InitNumber(ctx, init, "clientY", 0);
                state.ScreenX = InitNumber(ctx, init, "screenX", 0);
                state.ScreenY = InitNumber(ctx, init, "screenY", 0);
                state.Button = (int)InitNumber(ctx, init, "button", 0);
                state.Buttons = (int)InitNumber(ctx, init, "buttons", 0);
                // which: an explicit init value wins here; the
                // legacy default mapping runs below so constructor
                // calls without any init dict derive it too.
                if (InitPresent(ctx, init, "which")) state.Which = (int)InitNumber(ctx, init, "which", 0);
                ReadModifiers(ctx, init, state);
                state.RelatedTargetValue = InitObjectValue(ctx, init, "relatedTarget");
            }
            if (kind == "PointerEvent")
            {
                state.PointerId = InitNumber(ctx, init, "pointerId", 0);
                state.PointerWidth = InitNumber(ctx, init, "width", 1);
                state.PointerHeight = InitNumber(ctx, init, "height", 1);
                state.Pressure = InitNumber(ctx, init, "pressure", 0);
                state.TangentialPressure = InitNumber(ctx, init, "tangentialPressure", 0);
                state.TiltX = (int)InitNumber(ctx, init, "tiltX", 0);
                state.TiltY = (int)InitNumber(ctx, init, "tiltY", 0);
                state.Twist = (int)InitNumber(ctx, init, "twist", 0);
                state.PointerType = InitString(ctx, init, "pointerType", "");
                state.IsPrimary = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isPrimary"));
            }
            if (kind == "KeyboardEvent")
            {
                state.Key = InitString(ctx, init, "key", "");
                state.Code = InitString(ctx, init, "code", "");
                state.KeyCode = (int)InitNumber(ctx, init, "keyCode", 0);
                // which defaults to keyCode below when the init
                // dict omits it (Chrome reports 37 for
                // {keyCode: 37}); charCode defaults to 0.
                if (InitPresent(ctx, init, "which")) state.Which = (int)InitNumber(ctx, init, "which", 0);
                state.CharCode = (int)InitNumber(ctx, init, "charCode", 0);
                state.Location = (int)InitNumber(ctx, init, "location", 0);
                state.Repeat = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "repeat"));
                state.IsComposing = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isComposing"));
                ReadModifiers(ctx, init, state);
            }
            if (kind == "FocusEvent")
                state.RelatedTargetValue = InitObjectValue(ctx, init, "relatedTarget");
            if (kind == "ErrorEvent")
            {
                state.ErrorMessage = InitString(ctx, init, "message", "");
                state.ErrorFilename = InitString(ctx, init, "filename", "");
                state.ErrorLineno = InitNumber(ctx, init, "lineno", 0);
                state.ErrorColno = InitNumber(ctx, init, "colno", 0);
                state.ErrorValue = InitObjectValue(ctx, init, "error");
            }
            if (kind == "WheelEvent")
            {
                state.DeltaX = InitNumber(ctx, init, "deltaX", 0);
                state.DeltaY = InitNumber(ctx, init, "deltaY", 0);
                state.DeltaZ = InitNumber(ctx, init, "deltaZ", 0);
                state.DeltaMode = (int)InitNumber(ctx, init, "deltaMode", 0);
            }
            if (kind == "InputEvent")
            {
                var data = GetNamedProp(ctx, init, "data");
                state.Data = data == IntPtr.Zero || JSValueIsUndefined(ctx, data) || JSValueIsNull(ctx, data) ? null : ToManagedString(ctx, data);
                state.InputType = InitString(ctx, init, "inputType", "");
                state.IsComposing = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isComposing"));
            }
            if (kind == "CompositionEvent")
            {
                var data = GetNamedProp(ctx, init, "data");
                state.Data = data == IntPtr.Zero || JSValueIsUndefined(ctx, data) || JSValueIsNull(ctx, data) ? "" : ToManagedString(ctx, data);
            }
            if (kind == "MediaQueryListEvent")
            {
                state.MediaText = InitString(ctx, init, "media", "");
                state.MatchesValue = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "matches"));
            }
            if (kind == "AnimationEvent")
            {
                state.AnimationName = InitString(ctx, init, "animationName", "");
                state.ElapsedTime = InitNumber(ctx, init, "elapsedTime", 0);
                state.PseudoElement = InitString(ctx, init, "pseudoElement", "");
            }
            if (kind == "TransitionEvent")
            {
                state.PropertyName = InitString(ctx, init, "propertyName", "");
                state.ElapsedTime = InitNumber(ctx, init, "elapsedTime", 0);
                state.PseudoElement = InitString(ctx, init, "pseudoElement", "");
            }
            if (kind == "StorageEvent")
            {
                state.StorageKey = InitNullableString(ctx, init, "key");
                state.StorageOldValue = InitNullableString(ctx, init, "oldValue");
                state.StorageNewValue = InitNullableString(ctx, init, "newValue");
                state.StorageUrl = InitString(ctx, init, "url", "");
                var area = GetNamedProp(ctx, init, "storageArea");
                if (area != IntPtr.Zero && JSValueIsObject(ctx, area))
                {
                    state.StorageAreaValue = area;
                    JSValueProtect(ctx, area);
                }
            }
            if (kind == "MessageEvent")
            {
                var data = GetNamedProp(ctx, init, "data");
                if (data != IntPtr.Zero)
                {
                    state.MessageDataValue = data;
                    state.MessageHasData = true;
                    if (JSValueIsObject(ctx, data)) JSValueProtect(ctx, data);
                }
                state.MessageOrigin = InitString(ctx, init, "origin", "");
                state.MessageLastEventId = InitString(ctx, init, "lastEventId", "");
                state.MessageSourceValue = InitObjectValue(ctx, init, "source");
                var ports = GetNamedProp(ctx, init, "ports");
                if (ports != IntPtr.Zero && JSValueIsObject(ctx, ports))
                {
                    state.MessagePortsValue = ports;
                    JSValueProtect(ctx, ports);
                }
                else state.MessagePortsValue = MakeArray([]);
            }
        }
        if (kind == "MessageEvent" && state.MessagePortsValue == IntPtr.Zero)
            state.MessagePortsValue = MakeArray([]);
        // Legacy press identity defaults: when the init dict omits
        // which, MouseEvent derives button+1 on press-type events
        // (1 while held on move-type events, else 0) and
        // KeyboardEvent derives keyCode, matching Chrome with or
        // without an init dict at all.
        if ((kind is "MouseEvent" or "PointerEvent" or "WheelEvent") && !InitPresent(ctx, init, "which"))
            state.Which = DefaultMouseWhich(state.Type, state.Button, state.Buttons);
        if (kind == "KeyboardEvent" && !InitPresent(ctx, init, "which"))
            state.Which = state.KeyCode;
        // G6: a constructed CustomEvent with no init detail (or no
        // init dict at all) reads null, like the legacy default.
        if (kind == "CustomEvent" && state.Detail == IntPtr.Zero)
        {
            state.Detail = JSValueMakeNull(ctx);
            JSValueProtect(ctx, state.Detail);
        }
        var obj = NewEventObject(ctx, kind, state);
        JSValueProtect(ctx, obj);
        return obj;
    }

    /// <summary>Wraps an event state in its kind's host class
    /// (G3: shared with document.createEvent).</summary>
    private IntPtr NewEventObject(IntPtr ctx, string kind, EventState state)
        => JSObjectMake(ctx, EventClassFor(kind), GCHandle.ToIntPtr(GCHandle.Alloc(state)));

    private IntPtr EventClassFor(string kind) => kind switch
    {
        "MessageEvent" => messageEventClass,
        "UIEvent" => uiEventClass,
        "MouseEvent" => mouseEventClass,
        "PointerEvent" => pointerEventClass,
        "KeyboardEvent" => keyboardEventClass,
        "FocusEvent" => focusEventClass,
        "ErrorEvent" => errorEventClass,
        "WheelEvent" => wheelEventClass,
        "InputEvent" => inputEventClass,
        "CompositionEvent" => compositionEventClass,
        "AnimationEvent" => animationEventClass,
        "TransitionEvent" => transitionEventClass,
        "MediaQueryListEvent" => mediaQueryListEventClass,
        "StorageEvent" => storageEventClass,
        _ => eventClass,
    };

    /// <summary>Whether an init-dict member is present (not missing,
    /// undefined, or null): distinguishes an explicit zero from an
    /// absent member for init-wins-otherwise-derive members.</summary>
    private static bool InitPresent(IntPtr ctx, IntPtr init, string name)
    {
        if (init == IntPtr.Zero) return false;
        var value = GetNamedProp(ctx, init, name);
        return value != IntPtr.Zero && !JSValueIsUndefined(ctx, value) && !JSValueIsNull(ctx, value);
    }

    /// <summary>The legacy MouseEvent.which mapping Chrome applies
    /// when the init dict omits which: button+1 on press-type
    /// events, 1 while any button is held on move-type events,
    /// otherwise 0.</summary>
    private static int DefaultMouseWhich(string type, int button, int buttons) => type switch
    {
        "mousedown" or "mouseup" or "click" or "dblclick" or "contextmenu" => button is >= 0 and <= 2 ? button + 1 : 0,
        "mousemove" or "mouseover" or "mouseout" or "mouseenter" or "mouseleave" => buttons != 0 ? 1 : 0,
        _ => 0,
    };

    private static double InitNumber(IntPtr ctx, IntPtr init, string name, double fallback)
    {
        var value = GetNamedProp(ctx, init, name);
        if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return fallback;
        var number = JSValueToNumber(ctx, value, out _);
        return double.IsFinite(number) ? number : fallback;
    }

    private static string InitString(IntPtr ctx, IntPtr init, string name, string fallback)
    {
        var value = GetNamedProp(ctx, init, name);
        return value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value) ? fallback : ToManagedString(ctx, value);
    }

    private static IntPtr InitObjectValue(IntPtr ctx, IntPtr init, string name)
    {
        var value = GetNamedProp(ctx, init, name);
        if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return IntPtr.Zero;
        JSValueProtect(ctx, value);
        return value;
    }

    private static void ReadModifiers(IntPtr ctx, IntPtr init, EventState state)
    {
        state.CtrlKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "ctrlKey"));
        state.ShiftKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "shiftKey"));
        state.AltKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "altKey"));
        state.MetaKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "metaKey"));
        if (state.CtrlKey) state.Modifiers.Add("Control");
        if (state.ShiftKey) state.Modifiers.Add("Shift");
        if (state.AltKey) state.Modifiers.Add("Alt");
        if (state.MetaKey) state.Modifiers.Add("Meta");
    }
}

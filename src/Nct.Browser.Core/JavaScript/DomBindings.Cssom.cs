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
    private static List<CssomRule> ParseCssomRules(string text, CssomRule? parent, bool keyframes)
    {
        var rules = new List<CssomRule>();
        var clean = CssomStripComments(text);
        int i = 0;
        while (true)
        {
            CssomSkipWs(clean, ref i);
            if (i >= clean.Length) break;
            if (clean[i] == '@')
            {
                int start = i;
                if (!CssomFindRuleEnd(clean, ref i, stopAtSemi: true, out bool isBrace)) break;
                var head = clean[start..i].Trim();
                if (!isBrace)
                {
                    i++;
                    HandleCssomStatement(head, rules);
                    continue;
                }
                int kwEnd = start + 1;
                while (kwEnd < clean.Length && (char.IsLetterOrDigit(clean[kwEnd]) || clean[kwEnd] == '-')) kwEnd++;
                var keyword = clean[(start + 1)..kwEnd].ToLowerInvariant();
                var prelude = clean[kwEnd..i].Trim();
                var inner = CssomConsumeBlock(clean, ref i);
                HandleCssomBlock(keyword, prelude, inner, rules, parent);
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
                continue;
            }
            if (!IsCssomStylePrelude(qprelude)) continue;
            rules.Add(new CssomRule { Kind = CssomRuleKind.Style, Prelude = qprelude, Declarations = [.. CssStylesheet.ParseDeclarations(qinner)], Parent = parent });
        }
        return rules;
    }

    private static void HandleCssomStatement(string head, List<CssomRule> rules)
    {
        int k = 1;
        while (k < head.Length && (char.IsLetterOrDigit(head[k]) || head[k] == '-')) k++;
        var keyword = head[1..k].ToLowerInvariant();
        if (keyword == "namespace")
        {
            var prelude = head[k..].Trim();
            if (prelude.Length > 0) rules.Add(new CssomRule { Kind = CssomRuleKind.Namespace, Prelude = prelude });
        }
        // @import is stripped (ED 6.1.2); @charset, @layer statements and
        // every other block-less at-rule are dropped.
    }

    private static void HandleCssomBlock(string keyword, string prelude, string inner, List<CssomRule> rules, CssomRule? parent)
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
                rule.Children = ParseCssomRules(inner, rule, keyframes: false);
                foreach (var child in rule.Children) child.Parent = rule;
                rules.Add(rule);
                break;
            }
            case "keyframes":
            {
                if (prelude.Length == 0) break;
                var rule = new CssomRule { Kind = CssomRuleKind.Keyframes, Prelude = prelude, Parent = parent };
                rule.Children = ParseCssomRules(inner, rule, keyframes: true);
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
            // @layer blocks, @import/@charset/@namespace block forms and
            // every other block at-rule are dropped (layers are later).
        }
    }

    private static bool IsCssomStylePrelude(string prelude)
    {
        if (prelude.Length == 0) return false;
        var bare = CssomStripStrings(prelude);
        if (bare.Contains(';') || bare.Contains('}')) return false;
        try { BrowserSelector.ParseList(prelude); return true; }
        catch { return false; }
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
            var slot = CssomCollapseWs(part.Trim());
            if (slot.Length > 0) parts.Add(slot);
        }
        return string.Join(", ", parts);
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
            default:
            {
                return "@namespace " + CssomCollapseWs(rule.Prelude) + ";";
            }
        }
    }

    private static string NormalizeCssomKeyframeSelector(string prelude)
    {
        var parts = new List<string>();
        foreach (var part in CssomSplitTopLevel(prelude, ','))
        {
            var slot = CssomCollapseWs(part.Trim()).ToLowerInvariant();
            parts.Add(slot is "from" ? "0%" : slot is "to" ? "100%" : slot);
        }
        return string.Join(", ", parts);
    }

    private static int CssomRuleType(CssomRuleKind kind) => kind switch
    {
        CssomRuleKind.Style => 1,
        CssomRuleKind.Media => 4,
        CssomRuleKind.FontFace => 5,
        CssomRuleKind.Page => 6,
        CssomRuleKind.Keyframes => 7,
        CssomRuleKind.Keyframe => 8,
        CssomRuleKind.Namespace => 10,
        _ => 12,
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

    private IntPtr CreateCssomRuleSubclass(string name)
    {
        var cls = CreateClass(name, [], [], cssRuleClass);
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
            ("FONT_FACE_RULE", 5), ("PAGE_RULE", 6), ("MARGIN_RULE", 9), ("NAMESPACE_RULE", 10),
        ];
        foreach (var (codeName, codeValue) in consts)
        {
            var value = JSValueMakeNumber(context, codeValue);
            SetProp(ruleCtor, codeName, value);
            SetProp(cssRulePrototype, codeName, value);
        }
        cssStyleRuleClass = CreateCssomRuleSubclass("CSSStyleRule");
        cssMediaRuleClass = CreateCssomRuleSubclass("CSSMediaRule");
        cssSupportsRuleClass = CreateCssomRuleSubclass("CSSSupportsRule");
        cssFontFaceRuleClass = CreateCssomRuleSubclass("CSSFontFaceRule");
        cssPageRuleClass = CreateCssomRuleSubclass("CSSPageRule");
        cssKeyframesRuleClass = CreateCssomRuleSubclass("CSSKeyframesRule");
        cssKeyframeRuleClass = CreateCssomRuleSubclass("CSSKeyframeRule");
        cssNamespaceRuleClass = CreateCssomRuleSubclass("CSSNamespaceRule");
        cssRuleListClass = CreateCssomIndexedClass("CSSRuleList", [], CssRuleListFunctions(), hasCssRuleListProperty, getCssRuleListProperty);
        MakeInterface("CSSRuleList", objectProto, InterfaceKind.Illegal);
        AdoptClassPrototype(cssRuleListClass, "CSSRuleList", objectProto);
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
    private static void InstallCssomRules(CssomSheetState state, string text)
    {
        foreach (var old in state.RuleWrappers.Values) JSValueUnprotect(state.Bindings.context, old);
        state.RuleWrappers.Clear();
        state.Rules = ParseCssomRules(text, null, keyframes: false);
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
        if (CssomSheetOf(obj) is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetSheetParent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CssomSheetOf(obj) is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNull(ctx);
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
        return holder.Sheet.Self;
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
            InterfaceKind.WheelEvent => "(function WheelEvent(type, init) { return __nctConstructEvent(type, init, 'WheelEvent'); })",
            InterfaceKind.InputEvent => "(function InputEvent(type, init) { return __nctConstructEvent(type, init, 'InputEvent'); })",
            InterfaceKind.CompositionEvent => "(function CompositionEvent(type, init) { return __nctConstructEvent(type, init, 'CompositionEvent'); })",
            InterfaceKind.MediaQueryListEvent => "(function MediaQueryListEvent(type, init) { return __nctConstructEvent(type, init, 'MediaQueryListEvent'); })",
            InterfaceKind.StorageEvent => "(function StorageEvent(type, init) { return __nctConstructEvent(type, init, 'StorageEvent'); })",
            InterfaceKind.MessageEvent => "(function MessageEvent(type, init) { return __nctConstructEvent(type, init, 'MessageEvent'); })",
            InterfaceKind.PromiseRejectionEvent => "(function PromiseRejectionEvent(type, init) { if (!init || (typeof init !== 'object' && typeof init !== 'function') || !('promise' in init) || !('reason' in init)) throw new TypeError('PromiseRejectionEvent constructor: an init dict with promise and reason members is required.'); if (init.promise === null || (typeof init.promise !== 'object' && typeof init.promise !== 'function')) throw new TypeError('PromiseRejectionEvent constructor: the promise member must be an object.'); return __nctConstructPromiseRejectionEvent(type, init); })",
            InterfaceKind.AnimationEvent => "(function AnimationEvent(type, init) { return __nctConstructEvent(type, init, 'AnimationEvent'); })",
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
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var init = args[1];
            state.Bubbles = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "bubbles"));
            state.Cancelable = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "cancelable"));
            state.Composed = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "composed"));
            if (kind == "CustomEvent")
            {
                state.Detail = GetNamedProp(ctx, init, "detail");
                if (state.Detail != IntPtr.Zero) JSValueProtect(ctx, state.Detail);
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
                state.Location = (int)InitNumber(ctx, init, "location", 0);
                state.Repeat = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "repeat"));
                state.IsComposing = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isComposing"));
                ReadModifiers(ctx, init, state);
            }
            if (kind == "FocusEvent")
                state.RelatedTargetValue = InitObjectValue(ctx, init, "relatedTarget");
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
        var cls = kind switch
        {
            "MessageEvent" => messageEventClass,
            "UIEvent" => uiEventClass,
            "MouseEvent" => mouseEventClass,
            "PointerEvent" => pointerEventClass,
            "KeyboardEvent" => keyboardEventClass,
            "FocusEvent" => focusEventClass,
            "WheelEvent" => wheelEventClass,
            "InputEvent" => inputEventClass,
            "CompositionEvent" => compositionEventClass,
            "AnimationEvent" => animationEventClass,
            "MediaQueryListEvent" => mediaQueryListEventClass,
            "StorageEvent" => storageEventClass,
            _ => eventClass,
        };
        var obj = JSObjectMake(ctx, cls, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        return obj;
    }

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

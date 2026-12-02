namespace Nct.Browser.Core.JavaScript;

/// <summary>Lists the static module specifiers a module source
/// declares — <c>import … from 'x'</c>, <c>import 'x'</c>,
/// <c>export … from 'x'</c> — for graph discovery ahead of native
/// evaluation (the view fetches the graph through the checked
/// transport and registers the sources with the engine; see
/// JavaScriptCoreEngine.SetModuleSources).
///
/// The scan is lexical, with the discipline the rest of the script
/// tooling uses: line and block comments, strings, template
/// literals (skipped whole — a specifier-shaped string inside one
/// is data, and a dynamic import inside a ${ } is a runtime
/// concern, not a static dependency) and regex literals are never
/// mistaken for statements. Dynamic import() and import.meta are
/// likewise runtime concerns and are not collected.</summary>
public static class ModuleGraphScanner
{
    private enum TokenKind { Ident, String, Punct, Other }

    private readonly record struct Token(TokenKind Kind, string Text);

    public static IReadOnlyList<string> Specifiers(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var tokens = Lex(source);
        var specifiers = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind != TokenKind.Ident) continue;
            if (i > 0 && tokens[i - 1] is { Kind: TokenKind.Punct, Text: "." }) continue; // obj.import / obj.export
            if (token.Text == "import")
            {
                if (i + 1 >= tokens.Count) break;
                var next = tokens[i + 1];
                if (next.Kind == TokenKind.String) { specifiers.Add(next.Text); continue; }
                if (next is { Kind: TokenKind.Punct, Text: "(" } or { Kind: TokenKind.Punct, Text: "." }) continue; // dynamic import / import.meta
                ScanForFrom(tokens, i + 1, specifiers);
            }
            else if (token.Text == "export")
            {
                ScanForFrom(tokens, i + 1, specifiers);
            }
        }
        return specifiers;
    }

    /// <summary>Scans a statement's tokens for `from 'x'`, stopping
    /// at the statement's end (';', another import/export, or an
    /// '=' that starts an initializer — a plain export declaration
    /// has no from-clause).</summary>
    private static void ScanForFrom(List<Token> tokens, int start, List<string> specifiers)
    {
        for (var j = start; j < tokens.Count; j++)
        {
            var t = tokens[j];
            if (t is { Kind: TokenKind.Punct, Text: ";" } or { Kind: TokenKind.Punct, Text: "=" }) return;
            if (t.Kind == TokenKind.Ident && (t.Text == "import" || t.Text == "export")) return;
            if (t.Kind == TokenKind.Ident && t.Text == "from"
                && !(j > 0 && tokens[j - 1] is { Kind: TokenKind.Punct, Text: "." })
                && j + 1 < tokens.Count && tokens[j + 1].Kind == TokenKind.String)
            {
                specifiers.Add(tokens[j + 1].Text);
                return;
            }
        }
    }

    private static List<Token> Lex(string src)
    {
        var tokens = new List<Token>();
        var i = 0;
        var operand = false; // last significant token can end an expression (regex vs divide)
        while (i < src.Length)
        {
            var c = src[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
            {
                while (i < src.Length && src[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/')) i++;
                i = Math.Min(i + 2, src.Length);
                continue;
            }
            if (c == '/' && !operand)
            {
                // Regex literal: skip to the closing slash, honoring
                // escapes and character classes, then any flags.
                i++;
                var inClass = false;
                while (i < src.Length)
                {
                    if (src[i] == '\\') { i += 2; continue; }
                    if (src[i] == '[') inClass = true;
                    else if (src[i] == ']') inClass = false;
                    else if (src[i] == '/' && !inClass) { i++; break; }
                    else if (src[i] == '\n') break;
                    i++;
                }
                while (i < src.Length && char.IsLetter(src[i])) i++;
                tokens.Add(new Token(TokenKind.Other, "regex"));
                operand = true;
                continue;
            }
            if (c == '\'' || c == '"')
            {
                var value = ReadString(src, ref i);
                tokens.Add(new Token(TokenKind.String, value));
                operand = true;
                continue;
            }
            if (c == '`')
            {
                SkipTemplate(src, ref i);
                tokens.Add(new Token(TokenKind.Other, "template"));
                operand = true;
                continue;
            }
            if (char.IsLetter(c) || c == '_' || c == '$')
            {
                var start = i;
                while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '_' || src[i] == '$')) i++;
                var word = src[start..i];
                tokens.Add(new Token(TokenKind.Ident, word));
                // Keywords that introduce an expression leave the
                // scanner in operator position (a regex may follow).
                operand = word is not ("return" or "typeof" or "instanceof" or "in" or "of" or "new" or "delete" or "void" or "yield" or "await" or "case" or "throw");
                continue;
            }
            if (char.IsDigit(c))
            {
                while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '.' || src[i] == '_')) i++;
                tokens.Add(new Token(TokenKind.Other, "number"));
                operand = true;
                continue;
            }
            tokens.Add(new Token(TokenKind.Punct, c.ToString()));
            operand = c is ')' or ']';
            i++;
        }
        return tokens;
    }

    private static string ReadString(string src, ref int i)
    {
        var quote = src[i];
        i++;
        var sb = new System.Text.StringBuilder();
        while (i < src.Length)
        {
            var c = src[i];
            if (c == '\\' && i + 1 < src.Length)
            {
                var escaped = src[i + 1];
                if (escaped is 'u' or 'x')
                {
                    var count = escaped == 'u' ? 4 : 2;
                    var start = i + 2;
                    if (escaped == 'u' && start < src.Length && src[start] == '{')
                    {
                        var end = src.IndexOf('}', start + 1);
                        if (end > start + 1 && int.TryParse(src.AsSpan(start + 1, end - start - 1), System.Globalization.NumberStyles.HexNumber, null, out var codePoint) && codePoint <= 0x10ffff)
                        { sb.Append(char.ConvertFromUtf32(codePoint)); i = end + 1; continue; }
                    }
                    else if (start + count <= src.Length && int.TryParse(src.AsSpan(start, count), System.Globalization.NumberStyles.HexNumber, null, out var code))
                    { sb.Append((char)code); i = start + count; continue; }
                }
                if (escaped is '\n' or '\r')
                { i += escaped == '\r' && i + 2 < src.Length && src[i + 2] == '\n' ? 3 : 2; continue; }
                sb.Append(escaped switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    _ => escaped,
                });
                i += 2;
                continue;
            }
            if (c == quote) { i++; break; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>Skips a template literal whole, tracking ${ }
    /// nesting (inside which strings and nested templates may
    /// appear) — the contents never yield static specifiers.</summary>
    private static void SkipTemplate(string src, ref int i)
    {
        i++; // opening backtick
        var depth = 0;
        while (i < src.Length)
        {
            var c = src[i];
            if (c == '\\') { i += 2; continue; }
            if (depth == 0 && c == '`') { i++; return; }
            if (c == '$' && i + 1 < src.Length && src[i + 1] == '{') { depth++; i += 2; continue; }
            if (depth > 0)
            {
                if (c == '{') { depth++; i++; continue; }
                if (c == '}') { depth--; i++; continue; }
                if (c == '\'' || c == '"') { ReadString(src, ref i); continue; }
                if (c == '`') { SkipTemplate(src, ref i); continue; }
            }
            i++;
        }
    }
}

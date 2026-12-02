namespace Nct.Browser.Core.JavaScript;

/// <summary>Why a module was rejected by the experimental
/// transform. The transform fails CLOSED: anything it cannot
/// rewrite with confidence is an error, never a guess.</summary>
public sealed class ModuleTransformException(string message) : Exception(message);

/// <summary>One import declaration, in source order. DepIndex is
/// the index into TransformedModule.Dependencies.</summary>
public sealed record ModuleImportBinding(int DepIndex, string? DefaultName,
    List<(string Imported, string Local)> Named, string? NamespaceName, bool SideEffectOnly);

/// <summary>The result of transforming one module: the dependency
/// specifiers (imports and re-exports, in source order), the
/// prologue that binds imports from the dependency export objects
/// (with {dep:N} placeholders for the Nth dependency's exports
/// object expression), the rewritten body, and the epilogue that
/// publishes this module's exports onto __exports (with the same
/// placeholders).</summary>
public sealed record TransformedModule(
    List<string> Dependencies,
    string Prologue,
    string Body,
    string Epilogue);

/// <summary>
/// The EXPERIMENTAL module transform (see
/// tasks-lists/javascript-module-scripts.md for the spike record
/// and the decision). The bundled JavaScriptCore exposes no C API
/// module entry point, so module scripts are rewritten to classic
/// scripts over a realm-local registry:
///
///   (function () { "use strict";
///     var __exports = {}; __nctModules[KEY] = __exports;
///     var __dep0 = __nctModules[DEP0]; ...
///     [prologue: const bindings from the dependency objects]
///     [body: the module with import/export syntax removed]
///     [epilogue: __exports.name = name; ...]
///   })();
///
/// The runner evaluates dependencies first (acyclic post-order),
/// so snapshot bindings read fully-evaluated exports. KNOWN
/// SEMANTIC DEVIATIONS, stated plainly: (1) no live bindings — a
/// dependency's let/const export mutated AFTER its evaluation (by
/// its own exported functions) is not re-read by importers;
/// namespace objects are shared by identity, so properties the
/// epilogue set are stable. (2) Cyclic graphs are REJECTED with a
/// diagnostic, not evaluated. (3) Dynamic import() and import.meta
/// are rejected by the transform wherever its scanner walks —
/// including inside exported declarations; a top-level await is
/// not valid inside the generated classic wrapper, so the
/// engine's syntax check fails such a module closed, with a
/// diagnostic, rather than executing it.
///
/// The scanner is a lexical top-level walker, not a full parser:
/// it tracks strings, templates, comments and (heuristically)
/// regex literals, plus bracket depth, and only treats import /
/// export as declarations at statement starts, where the grammar
/// requires them to be. A clause it cannot parse exactly is a
/// rejection. The rewritten output is additionally syntax-checked
/// by the engine when the runner evaluates it, so a scanner error
/// surfaces as a module failure, not silent misexecution.
/// </summary>
public static class ModuleTransform
{
    public static TransformedModule Transform(string source)
    {
        var scanner = new Scanner(source);
        return scanner.Run();
    }

    private sealed class Scanner
    {
        private readonly string src;
        private int pos;
        private readonly List<string> dependencies = [];
        private readonly List<ModuleImportBinding> imports = [];
        private readonly List<(int DepIndex, List<(string Imported, string Exported)> Named, bool Star, string? NamespaceName)> reExports = [];
        private readonly List<(string Local, string Exported)> exportBindings = [];
        private readonly System.Text.StringBuilder body = new();
        // Lexical state for the verbatim walk.
        private int depth;                 // {} () [] nesting
        private bool canStartStatement = true;
        private int lastTokenKind;         // 0 none/op, 1 value (ident/number/string/template/regex/close-value)

        public Scanner(string source) => src = source;

        public TransformedModule Run()
        {
            while (pos < src.Length)
            {
                var c = src[pos];
                if (char.IsWhiteSpace(c)) { body.Append(c); pos++; continue; }
                if (c == '/' && Peek(1) == '/') { CopyLineComment(); continue; }
                if (c == '/' && Peek(1) == '*') { CopyBlockComment(); continue; }
                if (c == '"' || c == '\'') { CopyString(c); lastTokenKind = 1; canStartStatement = false; continue; }
                if (c == '`') { CopyTemplate(); lastTokenKind = 1; canStartStatement = false; continue; }
                if (c == '/' && lastTokenKind == 0) { CopyRegex(); lastTokenKind = 1; canStartStatement = false; continue; }
                if (IsIdentStart(c))
                {
                    var wordStart = pos;
                    var word = ReadWord();
                    if (depth == 0 && canStartStatement && word == "import") { ParseImport(); continue; }
                    if (depth == 0 && canStartStatement && word == "export") { ParseExport(); continue; }
                    if (word == "import") RejectImportOperator(wordStart);
                    body.Append(word);
                    lastTokenKind = 1; canStartStatement = false;
                    continue;
                }
                if (char.IsDigit(c)) { CopyNumber(); lastTokenKind = 1; canStartStatement = false; continue; }
                if (c is '{' or '(' or '[') { depth++; body.Append(c); pos++; lastTokenKind = 0; canStartStatement = false; continue; }
                if (c is '}' or ')' or ']')
                {
                    depth--;
                    body.Append(c); pos++;
                    lastTokenKind = c == '}' ? 0 : 1;
                    canStartStatement = depth == 0 && c == '}';
                    continue;
                }
                if (c == ';') { body.Append(c); pos++; lastTokenKind = 0; canStartStatement = depth == 0; continue; }
                body.Append(c); pos++;
                lastTokenKind = 0; canStartStatement = false;
            }
            return new TransformedModule(dependencies, BuildPrologue(), body.ToString(), BuildEpilogue());
        }

        /// <summary>Throws when the "import" word ending at the
        /// current position is the dynamic-import operator or
        /// import.meta rather than a member name (obj.import is
        /// ordinary code). Called with pos just past the word.</summary>
        private void RejectImportOperator(int wordStart)
        {
            var prev = wordStart - 1;
            while (prev >= 0 && char.IsWhiteSpace(src[prev])) prev--;
            if (prev >= 0 && src[prev] == '.') return;
            if (PeekAfterWord() == '(')
                throw new ModuleTransformException("dynamic import() is not supported by the experimental module transform");
            if (PeekAfterWord() == '.')
                throw new ModuleTransformException("import.meta is not supported by the experimental module transform");
        }

        private char Peek(int ahead) => pos + ahead < src.Length ? src[pos + ahead] : '\0';

        private char PeekAfterWord()
        {
            var saved = pos;
            SkipTrivia();
            var result = pos < src.Length ? src[pos] : '\0';
            pos = saved;
            return result;
        }

        private static bool IsIdentStart(char c) => char.IsLetter(c) || c is '_' or '$';
        private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

        private string ReadWord()
        {
            var start = pos;
            while (pos < src.Length && IsIdentPart(src[pos])) pos++;
            return src[start..pos];
        }

        private void CopyLineComment() { var start = pos; while (pos < src.Length && src[pos] != '\n') pos++; body.Append(src[start..pos]); }
        private void CopyBlockComment() { var start = pos; pos += 2; while (pos + 1 < src.Length && !(src[pos] == '*' && src[pos + 1] == '/')) pos++; pos = Math.Min(pos + 2, src.Length); body.Append(src[start..pos]); }
        private void CopyString(char quote)
        {
            var start = pos; pos++;
            while (pos < src.Length)
            {
                if (src[pos] == '\\') { pos += 2; continue; }
                if (src[pos] == quote) { pos++; break; }
                pos++;
            }
            body.Append(src[start..pos]);
        }
        private void CopyTemplate()
        {
            var start = pos; pos++;
            var nested = 0;
            while (pos < src.Length)
            {
                var c = src[pos];
                if (c == '\\') { pos += 2; continue; }
                if (c == '`' && nested == 0) { pos++; break; }
                if (c == '$' && Peek(1) == '{')
                    throw new ModuleTransformException("template interpolation is not supported by the experimental module transform");
                if (c == '}' && nested > 0) { nested--; pos++; continue; }
                if (c is '"' or '\'' && nested > 0) { CopyStringNested(c); continue; }
                pos++;
            }
            body.Append(src[start..pos]);
        }
        private void CopyStringNested(char quote)
        {
            pos++;
            while (pos < src.Length)
            {
                if (src[pos] == '\\') { pos += 2; continue; }
                if (src[pos] == quote) { pos++; return; }
                pos++;
            }
        }
        private void CopyRegex()
        {
            var start = pos; pos++;
            var inClass = false;
            while (pos < src.Length)
            {
                var c = src[pos];
                if (c == '\\') { pos += 2; continue; }
                if (c == '[') inClass = true;
                else if (c == ']') inClass = false;
                else if (c == '/' && !inClass) { pos++; break; }
                else if (c == '\n') break; // unterminated: let the engine's syntax check report it
                pos++;
            }
            while (pos < src.Length && IsIdentPart(src[pos])) pos++; // flags
            body.Append(src[start..pos]);
        }
        private void CopyNumber() { var start = pos; while (pos < src.Length && (char.IsLetterOrDigit(src[pos]) || src[pos] is '.' or '_')) pos++; body.Append(src[start..pos]); }

        // ---- clause-level parsing over the raw text ----------------
        // The clause reader works on the raw source from `pos`
        // (just past the import/export keyword), skipping whitespace
        // and comments, and consuming exact grammar shapes.

        private void SkipTrivia()
        {
            while (pos < src.Length)
            {
                if (char.IsWhiteSpace(src[pos])) { pos++; continue; }
                if (src[pos] == '/' && Peek(1) == '/') { while (pos < src.Length && src[pos] != '\n') pos++; continue; }
                if (src[pos] == '/' && Peek(1) == '*') { pos += 2; while (pos + 1 < src.Length && !(src[pos] == '*' && src[pos + 1] == '/')) pos++; pos = Math.Min(pos + 2, src.Length); continue; }
                break;
            }
        }

        private bool Consume(char c)
        {
            SkipTrivia();
            if (pos < src.Length && src[pos] == c) { pos++; return true; }
            return false;
        }

        private string? ReadIdentifier()
        {
            SkipTrivia();
            if (pos >= src.Length || !IsIdentStart(src[pos])) return null;
            return ReadWord();
        }

        private string? ReadStringLiteral()
        {
            SkipTrivia();
            if (pos >= src.Length || src[pos] is not ('"' or '\'')) return null;
            var quote = src[pos]; pos++;
            var start = pos;
            while (pos < src.Length && src[pos] != quote)
            {
                if (src[pos] == '\\') throw new ModuleTransformException("escaped module specifiers are not supported by the experimental module transform");
                pos++;
            }
            if (pos >= src.Length) return null;
            var value = src[start..pos];
            pos++;
            return value;
        }

        private void ExpectSemicolon()
        {
            SkipTrivia();
            if (pos < src.Length && src[pos] == ';') pos++;
            canStartStatement = true;
            lastTokenKind = 0;
        }

        private int AddDependency(string specifier)
        {
            var existing = dependencies.IndexOf(specifier);
            if (existing >= 0) return existing;
            dependencies.Add(specifier);
            return dependencies.Count - 1;
        }

        private void ParseImport()
        {
            // pos is just past "import".
            if (PeekAfterWord() == '(' || PeekAfterWord() == '.')
                throw new ModuleTransformException("dynamic import() / import.meta are not supported by the experimental module transform");
            SkipTrivia();
            if (pos < src.Length && src[pos] is '"' or '\'')
            {
                var spec = ReadStringLiteral() ?? throw new ModuleTransformException("import: expected a module specifier string");
                var dep = AddDependency(spec);
                imports.Add(new ModuleImportBinding(dep, null, [], null, SideEffectOnly: true));
                ExpectSemicolon();
                return;
            }
            string? defaultName = null;
            string? namespaceName = null;
            var named = new List<(string, string)>();
            if (pos < src.Length && src[pos] == '*')
            {
                pos++;
                if (ReadIdentifier() != "as") throw new ModuleTransformException("import: expected 'as' after '*'");
                namespaceName = ReadIdentifier() ?? throw new ModuleTransformException("import: expected a namespace name");
            }
            else if (pos < src.Length && src[pos] == '{')
            {
                ParseNamedImports(named);
            }
            else
            {
                defaultName = ReadIdentifier() ?? throw new ModuleTransformException("import: expected a default binding, '{' or '*'");
                if (Consume(','))
                {
                    SkipTrivia();
                    if (pos < src.Length && src[pos] == '*')
                    {
                        pos++;
                        if (ReadIdentifier() != "as") throw new ModuleTransformException("import: expected 'as' after '*'");
                        namespaceName = ReadIdentifier() ?? throw new ModuleTransformException("import: expected a namespace name");
                    }
                    else if (pos < src.Length && src[pos] == '{') ParseNamedImports(named);
                    else throw new ModuleTransformException("import: expected '{' or '*' after the default binding");
                }
            }
            if (ReadIdentifier() != "from") throw new ModuleTransformException("import: expected 'from'");
            var specifier = ReadStringLiteral() ?? throw new ModuleTransformException("import: expected a module specifier string");
            var index = AddDependency(specifier);
            imports.Add(new ModuleImportBinding(index, defaultName, named, namespaceName, SideEffectOnly: false));
            ExpectSemicolon();
        }

        private void ParseNamedImports(List<(string Imported, string Local)> named)
        {
            pos++; // '{'
            while (true)
            {
                SkipTrivia();
                if (pos < src.Length && src[pos] == '}') { pos++; return; }
                var imported = ReadIdentifier() ?? throw new ModuleTransformException("import: expected a name in the import list");
                var local = imported;
                SkipTrivia();
                var save = pos;
                if (ReadIdentifier() is { } maybeAs)
                {
                    if (maybeAs != "as") throw new ModuleTransformException("import: expected 'as' or '}' in the import list");
                    local = ReadIdentifier() ?? throw new ModuleTransformException("import: expected a local name after 'as'");
                }
                else pos = save;
                named.Add((imported, local));
                SkipTrivia();
                if (pos < src.Length && src[pos] == ',') { pos++; continue; }
                if (pos < src.Length && src[pos] == '}') { pos++; return; }
                throw new ModuleTransformException("import: expected ',' or '}' in the import list");
            }
        }

        private void ParseExport()
        {
            SkipTrivia();
            if (pos >= src.Length) throw new ModuleTransformException("export: unexpected end of input");
            var c = src[pos];
            if (c == '*')
            {
                pos++;
                SkipTrivia();
                int dep;
                string? nsName = null;
                var save = pos;
                if (ReadIdentifier() is { } word)
                {
                    if (word == "as") nsName = ReadIdentifier() ?? throw new ModuleTransformException("export: expected a namespace name after 'as'");
                    else if (word != "from") throw new ModuleTransformException("export: expected 'from' after '*'");
                    if (nsName is not null && ReadIdentifier() != "from") throw new ModuleTransformException("export: expected 'from'");
                }
                else { pos = save; throw new ModuleTransformException("export: expected 'from' after '*'"); }
                var spec = ReadStringLiteral() ?? throw new ModuleTransformException("export: expected a module specifier string");
                dep = AddDependency(spec);
                reExports.Add((dep, [], true, nsName));
                ExpectSemicolon();
                return;
            }
            if (c == '{')
            {
                var list = ParseNamedExports();
                SkipTrivia();
                var save = pos;
                if (ReadIdentifier() is { } word)
                {
                    if (word != "from") throw new ModuleTransformException("export: expected 'from', ';' or end of the export list");
                    var spec = ReadStringLiteral() ?? throw new ModuleTransformException("export: expected a module specifier string");
                    var dep = AddDependency(spec);
                    reExports.Add((dep, list, false, null));
                }
                else
                {
                    pos = save;
                    foreach (var (local, exported) in list) exportBindings.Add((local, exported));
                }
                ExpectSemicolon();
                return;
            }
            if (IsIdentStart(c))
            {
                var word = ReadIdentifier()!;
                switch (word)
                {
                    case "default":
                        ParseExportDefault();
                        return;
                    case "const":
                    case "let":
                    case "var":
                    {
                        body.Append(word).Append(' ');
                        var name = ReadIdentifier() ?? throw new ModuleTransformException("export: expected a declarator name");
                        body.Append(name);
                        exportBindings.Add((name, name));
                        CopyUntilSemicolon(rejectTopLevelComma: true);
                        return;
                    }
                    case "function":
                    case "class":
                    {
                        body.Append(word).Append(' ');
                        SkipTrivia();
                        if (word == "function" && pos < src.Length && src[pos] == '*') { body.Append('*'); pos++; }
                        var name = ReadIdentifier() ?? throw new ModuleTransformException($"export: expected a {word} name");
                        body.Append(name);
                        exportBindings.Add((name, name));
                        CopyBalancedDeclaration();
                        return;
                    }
                    case "async":
                    {
                        var next = ReadIdentifier();
                        if (next != "function") throw new ModuleTransformException("export: only 'async function' may follow 'async'");
                        body.Append("async function ");
                        SkipTrivia();
                        if (pos < src.Length && src[pos] == '*') { body.Append('*'); pos++; }
                        var name = ReadIdentifier() ?? throw new ModuleTransformException("export: expected an async function name");
                        body.Append(name);
                        exportBindings.Add((name, name));
                        CopyBalancedDeclaration();
                        return;
                    }
                    default:
                        throw new ModuleTransformException($"export: unsupported form 'export {word}'");
                }
            }
            throw new ModuleTransformException("export: unsupported form");
        }

        private List<(string Local, string Exported)> ParseNamedExports()
        {
            var list = new List<(string, string)>();
            pos++; // '{'
            while (true)
            {
                SkipTrivia();
                if (pos < src.Length && src[pos] == '}') { pos++; return list; }
                var local = ReadIdentifier() ?? throw new ModuleTransformException("export: expected a name in the export list");
                var exported = local;
                var save = pos;
                if (ReadIdentifier() is { } maybeAs)
                {
                    if (maybeAs != "as") throw new ModuleTransformException("export: expected 'as' or '}' in the export list");
                    exported = ReadIdentifier() ?? throw new ModuleTransformException("export: expected an exported name after 'as'");
                }
                else pos = save;
                list.Add((local, exported));
                SkipTrivia();
                if (pos < src.Length && src[pos] == ',') { pos++; continue; }
                if (pos < src.Length && src[pos] == '}') { pos++; return list; }
                throw new ModuleTransformException("export: expected ',' or '}' in the export list");
            }
        }

        private void ParseExportDefault()
        {
            SkipTrivia();
            var save = pos;
            if (pos < src.Length && IsIdentStart(src[pos]))
            {
                var word = ReadIdentifier()!;
                if (word is "function" or "class")
                {
                    SkipTrivia();
                    var nameStart = pos;
                    var name = ReadIdentifier();
                    if (name is not null)
                    {
                        // Named declaration: keep it, publish after.
                        body.Append(word).Append(' ').Append(name);
                        exportBindings.Add((name, "default"));
                        pos = nameStart + name.Length;
                        CopyBalancedDeclaration();
                        return;
                    }
                    pos = nameStart;
                    body.Append("__exports.default = ").Append(word).Append(' ');
                    CopyBalancedDeclaration();
                    return;
                }
                pos = save;
            }
            body.Append("__exports.default = ");
            CopyUntilSemicolon();
        }

        /// <summary>Copies raw source into the body until the
        /// terminating ';' at nesting depth 0 (or end of input),
        /// tracking lexical state so semicolons inside strings,
        /// templates, regexes and brackets do not end the copy.</summary>
        private void CopyUntilSemicolon(bool rejectTopLevelComma = false)
        {
            var localDepth = 0;
            var lastKind = 0;
            while (pos < src.Length)
            {
                var c = src[pos];
                if (c == ';' && localDepth == 0) { body.Append(c); pos++; canStartStatement = true; lastTokenKind = 0; return; }
                if (c == ',' && localDepth == 0 && rejectTopLevelComma)
                    throw new ModuleTransformException("multiple exported declarators are not supported by the experimental module transform");
                if (char.IsWhiteSpace(c)) { body.Append(c); pos++; continue; }
                if (c == '/' && Peek(1) == '/') { CopyLineComment(); continue; }
                if (c == '/' && Peek(1) == '*') { CopyBlockComment(); continue; }
                if (c is '"' or '\'') { CopyString(c); lastKind = 1; continue; }
                if (c == '`') { CopyTemplate(); lastKind = 1; continue; }
                if (c == '/' && lastKind == 0) { CopyRegex(); lastKind = 1; continue; }
                if (c is '{' or '(' or '[') localDepth++;
                if (c is '}' or ')' or ']') localDepth--;
                if (IsIdentStart(c)) { var ws = pos; var w = ReadWord(); if (w == "import") RejectImportOperator(ws); body.Append(w); lastKind = 1; continue; }
                if (char.IsDigit(c)) { CopyNumber(); lastKind = 1; continue; }
                body.Append(c); pos++;
                lastKind = c is ')' or ']' ? 1 : 0;
            }
            canStartStatement = true;
        }

        /// <summary>Copies a function/class declaration (its head is
        /// already partly in the body) through the closing '}' of
        /// its body at depth 0, then an optional ';'.</summary>
        private void CopyBalancedDeclaration()
        {
            var localDepth = 0;
            var lastKind = 0;
            var sawOpen = false;
            while (pos < src.Length)
            {
                var c = src[pos];
                if (char.IsWhiteSpace(c)) { body.Append(c); pos++; continue; }
                if (c == '/' && Peek(1) == '/') { CopyLineComment(); continue; }
                if (c == '/' && Peek(1) == '*') { CopyBlockComment(); continue; }
                if (c is '"' or '\'') { CopyString(c); lastKind = 1; continue; }
                if (c == '`') { CopyTemplate(); lastKind = 1; continue; }
                if (c == '/' && lastKind == 0) { CopyRegex(); lastKind = 1; continue; }
                if (c is '{' or '(' or '[') { if (c == '{') sawOpen = true; localDepth++; body.Append(c); pos++; lastKind = 0; continue; }
                if (c is '}' or ')' or ']')
                {
                    localDepth--;
                    body.Append(c); pos++;
                    lastKind = c == '}' ? 0 : 1;
                    if (c == '}' && sawOpen && localDepth == 0)
                    {
                        SkipTrivia();
                        if (pos < src.Length && src[pos] == ';') { body.Append(';'); pos++; }
                        canStartStatement = true; lastTokenKind = 0;
                        return;
                    }
                    continue;
                }
                if (IsIdentStart(c)) { var ws = pos; var w = ReadWord(); if (w == "import") RejectImportOperator(ws); body.Append(w); lastKind = 1; continue; }
                if (char.IsDigit(c)) { CopyNumber(); lastKind = 1; continue; }
                body.Append(c); pos++;
                lastKind = 0;
            }
            canStartStatement = true;
        }

        private string BuildPrologue()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var import in imports)
            {
                if (import.SideEffectOnly) continue;
                var dep = $"{{dep:{import.DepIndex}}}";
                if (import.NamespaceName is not null)
                    sb.Append("const ").Append(import.NamespaceName).Append(" = ").Append(dep).Append(";\n");
                if (import.DefaultName is not null)
                {
                    sb.Append("if (!Object.prototype.hasOwnProperty.call(").Append(dep).Append(", \"default\")) throw new SyntaxError(\"Missing default export\");\n");
                    sb.Append("const ").Append(import.DefaultName).Append(" = ").Append(dep).Append(".default;\n");
                }
                foreach (var (imported, local) in import.Named)
                {
                    sb.Append("if (!Object.prototype.hasOwnProperty.call(").Append(dep).Append(", \"").Append(imported).Append("\")) throw new SyntaxError(\"Missing export: ").Append(imported).Append("\");\n");
                    sb.Append("const ").Append(local).Append(" = ").Append(dep).Append('.').Append(imported).Append(";\n");
                }
            }
            foreach (var (depIndex, named, star, _) in reExports)
                if (!star)
                    foreach (var (imported, _) in named)
                        sb.Append("if (!Object.prototype.hasOwnProperty.call({dep:").Append(depIndex).Append("}, \"").Append(imported).Append("\")) throw new SyntaxError(\"Missing export: ").Append(imported).Append("\");\n");
            return sb.ToString();
        }

        private string BuildEpilogue()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var (depIndex, named, star, nsName) in reExports)
            {
                var dep = $"{{dep:{depIndex}}}";
                if (star && nsName is null)
                    sb.Append("for (const __k of Object.keys(").Append(dep).Append(")) { if (__k !== \"default\") __exports[__k] = ").Append(dep).Append("[__k]; }\n");
                else if (nsName is not null)
                    sb.Append("__exports.").Append(nsName).Append(" = ").Append(dep).Append(";\n");
                else
                    foreach (var (imported, exported) in named)
                        sb.Append("__exports.").Append(exported).Append(" = ").Append(dep).Append('.').Append(imported).Append(";\n");
            }
            foreach (var (local, exported) in exportBindings)
                sb.Append("__exports.").Append(exported).Append(" = ").Append(local).Append(";\n");
            return sb.ToString();
        }
    }
}

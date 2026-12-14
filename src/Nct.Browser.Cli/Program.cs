using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Text;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

if (args.Length == 2 && args[0] == "importprobe")
{
    var bytes = await File.ReadAllBytesAsync(args[1]);
    var probeUri = new Uri("http://127.0.0.1:18765/standard.html");
    var fetcher = new ImportProbeFetcher(probeUri, bytes);
    using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher);
    view.SetViewport(1084, 768);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var diagnostics = await view.NavigateAsync(probeUri);
    using var process = System.Diagnostics.Process.GetCurrentProcess();
    process.Refresh();
    Console.WriteLine($"navigation_ms={watch.Elapsed.TotalMilliseconds:F3} bytes={bytes.Length} diagnostics={diagnostics.Count} peak_working_set={process.PeakWorkingSet64} peak_pagefile={process.PeakPagedMemorySize64}");
    return 0;
}

if (args.Length == 0 || args[0] == "demo")
{
    // The fully managed path, end to end: document -> selectors -> cascade.
    var document = new BrowserDocument();
    var hero = document.CreateElement("div");
    var label = document.CreateElement("span");
    document.Insert(document.DocumentNode, hero);
    document.Insert(hero, label);
    document.Insert(label, document.CreateText("hello"));
    document.SetAttribute(hero, "id", "hero");
    document.SetAttribute(label, "style", "font-weight: bold");

    var sheet = CssStylesheet.CreateUserAgent()
        .Add("div", "color: red; font-size: 10px")
        .Add("#hero", "color: blue")
        .Add("span", "color: green !important");
    var computed = Cascade.Compute(document, sheet);
    foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
    {
        var style = computed[element.Id];
        Console.WriteLine($"<{element.Name}> display={style.Get("display")} color={style.Get("color")} font-size={style.Get("font-size")} font-weight={style.Get("font-weight")}");
    }
    var matches = BrowserSelector.Parse("#hero > span").QueryAll(document, document.DocumentNode);
    Console.WriteLine($"selector '#hero > span' matched {matches.Count} element(s)");
    return 0;
}

if (args[0] == "fetch" && args.Length == 2 && Uri.TryCreate(args[1], UriKind.Absolute, out var uri))
{
    var session = new BrowserSession(new LexborHtmlParser());
    try
    {
        var result = await session.NavigateAsync(uri);
        Console.WriteLine($"imported {result.Document.Descendants(result.Document.DocumentNode).Count()} nodes from {session.CurrentUri}");
        foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic: {diagnostic}");
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    catch (HttpRequestException ex) { Console.WriteLine($"fetch failed: {ex.Message}"); return 3; }
    return 0;
}

if (args[0] == "render" && args.Length == 2)
{
    // The full pipeline with real shaping and painting: document -> cascade ->
    // boxes -> layout (HarfBuzz measurements) -> fragments -> PNG (SkiaSharp).
    var document = new BrowserDocument();
    BrowserDocument.Node El(string tag, string? style, string? text, BrowserDocument.Node parent)
    {
        var node = document.CreateElement(tag);
        document.Insert(parent, node);
        if (style is not null) document.SetAttribute(node, "style", style);
        if (text is not null) document.Insert(node, document.CreateText(text));
        return node;
    }
    var root = El("div", "width: 420px; padding: 16px; background-color: #eef1f4", null, document.DocumentNode);
    El("div", "font-size: 30px; color: #1a3a8f", "NCT Browser", root);
    El("div", "font-size: 16px; color: #222222; margin-top: 8px", "A lightweight browser built on a guideline layout engine. Text is shaped with HarfBuzz, layout is computed from the box tree, and fragments are painted in order.", root);
    var row = El("div", "display: flex; gap: 8px; margin-top: 12px", null, root);
    El("div", "flex: 1; height: 40px; background-color: #d9534f", null, row);
    El("div", "flex: 1; height: 40px; background-color: #5cb85c", null, row);

    var sheet = CssStylesheet.CreateUserAgent();
    var computed = Cascade.Compute(document, sheet);
    var boxes = BoxGeneration.Generate(document, computed);
    using var measurer = new HarfBuzzTextMeasurer();
    var layout = DocumentLayout.Layout(boxes, computed, 480, measurer);
    double width = layout.Fragments.Count > 0 ? layout.Fragments[0].BorderBox.Width : 480;
    var png = FragmentPainter.RenderPng(layout, computed, width);
    File.WriteAllBytes(args[1], png);
    Console.WriteLine($"rendered {png.Length} bytes, {layout.Fragments.Count} fragments, height {(int)Math.Ceiling(layout.ContentHeight)} -> {args[1]}");
    foreach (var diagnostic in layout.Diagnostics) Console.WriteLine($"diagnostic: {diagnostic}");
    return 0;
}

if (args[0] == "fetchrender" && args.Length == 3 && Uri.TryCreate(args[1], UriKind.Absolute, out var pageUri))
{
    // A real page through the whole stack: HTTP -> Lexbor -> document -> cascade
    // -> boxes -> layout -> PNG.
    var session = new BrowserSession(new LexborHtmlParser());
    try
    {
        using var view = new BrowserPageView(session);
        var diagnostics = await view.NavigateAsync(pageUri);
        var png = view.RenderPng(1024);
        var layout = view.Layout!;
        File.WriteAllBytes(args[2], png);
        Console.WriteLine($"rendered {png.Length} bytes from {session.CurrentUri}: {layout.Fragments.Count} fragments, height {(int)Math.Ceiling(layout.ContentHeight)} -> {args[2]}");
        foreach (var diagnostic in diagnostics.Take(10)) Console.WriteLine($"diagnostic: {diagnostic}");
        foreach (var diagnostic in layout.Diagnostics.Take(10)) Console.WriteLine($"layout: {diagnostic}");
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    catch (HttpRequestException ex) { Console.WriteLine($"fetch failed: {ex.Message}"); return 3; }
    return 0;
}

if (args[0] == "fetchdump" && args.Length == 2 && Uri.TryCreate(args[1], UriKind.Absolute, out var dumpUri))
{
    var session = new BrowserSession(new LexborHtmlParser());
    try
    {
        var result = await session.NavigateAsync(dumpUri);
        void Dump(BrowserDocument.Node node, int depth)
        {
            foreach (var child in node.Children)
            {
                var label = child.Kind == BrowserNodeKind.Text ? $"text \"{(child.Text.Length > 40 ? child.Text[..40] : child.Text)}\""
                    : child.Kind == BrowserNodeKind.Comment ? "comment"
                    : $"<{child.Name}>";
                Console.WriteLine($"{new string(' ', depth * 2)}{label}");
                Dump(child, depth + 1);
            }
        }
        Dump(result.Document.DocumentNode, 0);
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    catch (HttpRequestException ex) { Console.WriteLine($"fetch failed: {ex.Message}"); return 3; }
    return 0;
}

if (args[0] == "parsefile" && args.Length is 2 or 3)
{
    var session = new BrowserSession(new LexborHtmlParser());
    try
    {
        var result = session.LoadBytes(File.ReadAllBytes(args[1]), args.Length == 3 ? args[2] : null);
        void Dump(BrowserDocument.Node node, int depth)
        {
            foreach (var child in node.Children)
            {
                var label = child.Kind == BrowserNodeKind.Text ? $"text \"{(child.Text.Length > 40 ? child.Text[..40] : child.Text)}\""
                    : child.Kind == BrowserNodeKind.Comment ? "comment"
                    : $"<{child.Name}>";
                Console.WriteLine($"{new string(' ', depth * 2)}{label}");
                Dump(child, depth + 1);
            }
        }
        Dump(result.Document.DocumentNode, 0);
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    return 0;
}

if (args[0] == "jseval" && args.Length == 2)
{
    try
    {
        using var engine = new JavaScriptCoreEngine();
        var result = engine.Evaluate(args[1]);
        Console.WriteLine(result is null ? "undefined/null" : $"{result} ({result.GetType().Name})");
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    catch (JavaScriptException ex) { Console.WriteLine($"js error: {ex.Message}"); return 4; }
    return 0;
}

if (args[0] == "jsdom" && args.Length == 3)
{
    // Parse a file, bind its document into JavaScriptCore, run a script against
    // the DOM, then show the mutated tree and the journal the script produced.
    var session = new BrowserSession(new LexborHtmlParser());
    try
    {
        var result = session.LoadBytes(File.ReadAllBytes(args[1]));
        using var engine = new JavaScriptCoreEngine();
        engine.BindDocument(result.Document);
        var before = result.Document.Version;
        var value = engine.Evaluate(args[2]);
        Console.WriteLine($"script result: {(value is null ? "undefined/null" : $"{value} ({value.GetType().Name})")}");
        Console.WriteLine($"document version {before} -> {result.Document.Version}; journal entries since load: {result.Document.Mutations.Count(m => m.Version > result.Document.JournalBaseVersion)}");
        void Dump(BrowserDocument.Node node, int depth)
        {
            foreach (var child in node.Children)
            {
                var label = child.Kind == BrowserNodeKind.Text ? $"text \"{(child.Text.Length > 40 ? child.Text[..40] : child.Text)}\""
                    : child.Kind == BrowserNodeKind.Comment ? "comment"
                    : $"<{child.Name}>";
                Console.WriteLine($"{new string(' ', depth * 2)}{label}");
                Dump(child, depth + 1);
            }
        }
        Dump(result.Document.DocumentNode, 0);
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    catch (JavaScriptException ex) { Console.WriteLine($"js error: {ex.Message}"); return 4; }
    return 0;
}

if (args[0] == "runfile" && args.Length == 3)
{
    // A page from disk through the whole shell pipeline: parse, author styles,
    // scripts, layout, paint.
    var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    try
    {
        var importDiagnostics = await view.LoadBytesAsync(File.ReadAllBytes(args[1]));
        var scriptDiagnostics = await view.RunScriptsAsync();
        var png = view.RenderPng(1024);
        File.WriteAllBytes(args[2], png);
        Console.WriteLine($"runfile: {png.Length} bytes, {view.Layout!.Fragments.Count} fragments, height {(int)Math.Ceiling(view.Layout.ContentHeight)} -> {args[2]}");
        foreach (var d in importDiagnostics.Take(5)) Console.WriteLine($"import: {d}");
        foreach (var d in view.StyleDiagnostics.Take(5)) Console.WriteLine($"style: {d}");
        foreach (var d in scriptDiagnostics.Take(5)) Console.WriteLine($"script: {d}");
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    return 0;
}

if (args[0] == "runpage" && args.Length == 3)
{
    // A live page through the whole shell pipeline: fetch, styles, images,
    // scripts, layout, paint.
    if (!Uri.TryCreate(args[1], UriKind.Absolute, out var runUri)) { Console.WriteLine("runpage needs an absolute URL"); return 1; }
    var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    try
    {
        var importDiagnostics = await view.NavigateAsync(runUri);
        var scriptDiagnostics = await view.RunScriptsAsync();
        var png = view.RenderPng(1024);
        File.WriteAllBytes(args[2], png);
        Console.WriteLine($"runpage: {png.Length} bytes, {view.Layout!.Fragments.Count} fragments, height {(int)Math.Ceiling(view.Layout.ContentHeight)} -> {args[2]}");
        foreach (var d in importDiagnostics.Take(5)) Console.WriteLine($"import: {d}");
        foreach (var d in view.StyleDiagnostics.Take(5)) Console.WriteLine($"style: {d}");
        foreach (var d in view.ImageDiagnostics.Take(5)) Console.WriteLine($"image: {d}");
        foreach (var d in scriptDiagnostics.Take(5)) Console.WriteLine($"script: {d}");
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    return 0;
}

if (args[0] == "clickfile" && args.Length == 4)
{
    // Load a page, run its scripts, dispatch a click at layout coordinates,
    // then print every text node so listener effects are visible.
    var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    try
    {
        await view.LoadBytesAsync(File.ReadAllBytes(args[1]));
        await view.RunScriptsAsync();
        view.Relayout(1024);
        var prevented = view.DispatchClick(double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture));
        Console.WriteLine($"click dispatched; default prevented: {prevented}");
        foreach (var node in view.Document!.Descendants(view.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Text))
            Console.WriteLine($"text: \"{node.Text}\"");
    }
    catch (NotSupportedException ex) { Console.WriteLine(ex.Message); return 2; }
    return 0;
}

if (args[0] == "fontprobe")
{
    // Text-rendering probe: compare the measurer's HarfBuzz-shaped advances
    // with the painter's text path (SKFont.MeasureText, the measurement
    // behind DrawText), and print the SKFont settings the painter's default
    // construction yields — the two shaping paths are separate, so their
    // agreement is measured here rather than assumed.
    var family = args.Length > 1 ? args[1] : "Arial";
    var size = args.Length > 2 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 16;
    var face = new FontFace(family);
    var typeface = FontResolver.Resolve(face);
    using var font = new SkiaSharp.SKFont(typeface, (float)size);
    Console.WriteLine($"family '{family}' resolves to: {typeface.FamilyName} (weight {typeface.FontStyle.Weight}, slant {typeface.FontStyle.Slant})");
    Console.WriteLine($"painter SKFont defaults: edging={font.Edging} hinting={font.Hinting} subpixel={font.Subpixel} linearMetrics={font.LinearMetrics} baselineSnap={font.BaselineSnap} forceAutoHinting={font.ForceAutoHinting}");
    var measurer = new HarfBuzzTextMeasurer();
    // The metrics the line box is built from: the default SKFont's
    // (hinting-snapped) metrics vs the same typeface with linear
    // metrics, plus what the measurer itself reports.
    var dm = font.Metrics;
    using var linearFont = new SkiaSharp.SKFont(typeface, (float)size) { LinearMetrics = true };
    var lm = linearFont.Metrics;
    var nat = measurer.Measure(" ", size, face);
    Console.WriteLine($"metrics default: ascent={dm.Ascent:F3} descent={dm.Descent:F3} leading={dm.Leading:F3} height={dm.Descent - dm.Ascent:F3}");
    Console.WriteLine($"metrics linear:  ascent={lm.Ascent:F3} descent={lm.Descent:F3} leading={lm.Leading:F3} height={lm.Descent - lm.Ascent:F3}");
    Console.WriteLine($"measurer: height={nat.Size.Height:F3} baseline={nat.Baseline:F3}");
    string[] probes = ["First flex item with enough", "ffi", "office", "AV", "To", "مرحبا بالعالم", "中文测试", "Wj"];
    foreach (var text in probes)
    {
        var shaped = measurer.Measure(text, size, face).Size.Width;
        var painted = font.MeasureText(text);
        Console.WriteLine($"  probe: shaped (measurer) {shaped:F2}  skfont (painter path) {painted:F2}  delta {painted - shaped:+0.00;-0.00}");
    }
    // Glyph-level detail for two probes: if the shaper's Codepoints are
    // glyph IDs, "ffi" collapses to a single ligature glyph whose id is
    // not a Unicode codepoint, and Points carry each glyph's origin.
    foreach (var text in new[] { "ffi", "AV" })
    {
        var result = FontFallback.Shape(text, typeface, (float)size);
        Console.WriteLine($"  glyphs \"{text}\": width={result.Width:F2} codepoints=[{string.Join(",", result.Codepoints)}] clusters=[{string.Join(",", result.Clusters)}] points=[{string.Join(" ", result.Points.Select(p => $"({p.X:F2},{p.Y:F2})"))}]");
    }
    var blobMethods = typeof(SkiaSharp.SKTextBlobBuilder).GetMethods().Where(m => m.Name.Contains("Allocate")).Select(m => m.Name).Distinct();
    Console.WriteLine($"  SKTextBlobBuilder allocate methods: {string.Join(", ", blobMethods)}");
    return 0;
}

if (args[0] == "hbprobe")
{
    // Raw HarfBuzzSharp shaping, bypassing Skia's shaper glue: face from
    // the typeface's own stream, font scaled to design units, advances
    // read back in font units. Isolates whether an advance discrepancy
    // lives in HarfBuzz itself or in the SKShaper layer above it.
    var family = args[1];
    var size = double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
    var text = string.Join(" ", args[3..]);
    var typeface = FontResolver.Resolve(new FontFace(family));
    using var stream = typeface.OpenStream();
    using var data = SkiaSharp.SKData.Create(stream);
    using var blob = new HarfBuzzSharp.Blob(data.Data, (int)data.Size, HarfBuzzSharp.MemoryMode.ReadOnly, null);
    using var hbFace = new HarfBuzzSharp.Face(blob, 0);
    using var hbFont = new HarfBuzzSharp.Font(hbFace);
    hbFont.SetScale(hbFace.UnitsPerEm, hbFace.UnitsPerEm);
    using var buffer = new HarfBuzzSharp.Buffer();
    buffer.AddUtf16(text);
    buffer.GuessSegmentProperties();
    hbFont.Shape(buffer);
    var positions = buffer.GlyphPositions;
    int total = 0;
    for (int i = 0; i < buffer.Length; i++)
    {
        total += positions[i].XAdvance;
        Console.WriteLine($"  glyph {buffer.GlyphInfos[i].Codepoint}: xAdvance={positions[i].XAdvance} units xOffset={positions[i].XOffset}");
    }
    Console.WriteLine($"hbprobe '{text}' in {typeface.FamilyName}: upem={hbFace.UnitsPerEm} total={total} units = {total * size / hbFace.UnitsPerEm:F4}px at {size}px");
    return 0;
}

if (args[0] == "fallbackprobe")
{
    // Script-aware fallback probe: for each probe character, its ICU
    // script (code + name, which also verifies the UnicodeScript
    // constants), the platform fallback MatchCharacter picks, whether
    // the candidate faces have the glyph, and the shaped advance in
    // each candidate face at 16px. Then whole strings through
    // FontFallback.SegmentText under a Segoe UI primary, showing the
    // segments and faces the current fallback produces.
    Console.WriteLine($"icu uscript available: {UnicodeScript.IsAvailable}");
    (int Cp, string Label)[] chars = [(0x3042, "あ hiragana"), (0x30A2, "ア katakana"), (0x3002, "。 ideographic full stop"), (0x3000, "　 ideographic space"), (0x6F22, "漢 han"), (0x4E2D, "中 han"), (0x41, "A latin"), (0x645, "م arabic"), (0x434, "Д cyrillic")];
    string[] candidates = ["Segoe UI", "Microsoft YaHei", "Yu Gothic", "Yu Gothic UI", "Meiryo", "Arial"];
    var faces = candidates.Select(name => (Name: name, Face: SkiaSharp.SKFontManager.Default.MatchFamily(name))).ToArray();
    foreach (var (cp, label) in chars)
    {
        var script = UnicodeScript.GetScript(cp);
        var match = SkiaSharp.SKFontManager.Default.MatchCharacter(cp);
        var cells = faces.Select(f => f.Face is null ? $"{f.Name}: (not installed)" : $"{f.Name}: glyph={(f.Face.GetGlyph(cp) != 0 ? "yes" : "no")} adv={(f.Face.GetGlyph(cp) != 0 ? FontFallback.Shape(char.ConvertFromUtf32(cp), f.Face, 16).Width : 0):F2}");
        Console.WriteLine($"U+{cp:X4} {label}: script={script} ({UnicodeScript.GetName(script)}) matchCharacter={match?.FamilyName ?? "(none)"}");
        foreach (var cell in cells) Console.WriteLine($"    {cell}");
    }
    var primary = new FontFace("Segoe UI");
    foreach (var text in new[] { "中文测试。", "あああ", "日本語テスト", "hello world", "مرحبا 123" })
    {
        var segments = FontFallback.SegmentText(text, primary);
        Console.WriteLine($"segments \"{text}\" under Segoe UI: {string.Join(" | ", segments.Select(s => $"\"{s.Text}\" -> {s.Typeface.FamilyName}"))}");
    }
    return 0;
}

Console.WriteLine("usage: Nct.Browser.Cli [demo | fetch <url> | render <file.png> | fetchrender <url> <file.png> | fetchdump <url> | parsefile <file> | jseval <script> | jsdom <file> <script> | runfile <file.html> <file.png> | runpage <url> <file.png> | clickfile <file.html> <x> <y> | fontprobe [family] [size] | fallbackprobe]");
return 1;

// Measurement transport: one buffered navigation response, all other
// resources fail. It never contacts the network or starts a server.
sealed class ImportProbeFetcher(Uri pageUri, byte[] bytes) : IResourceFetcher
{
    public Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        uri == pageUri ? Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", bytes)) :
        Task.FromException<FetchedPage>(new HttpRequestException("Probe resource unavailable: " + uri));

    public Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default) =>
        FetchAsync(uri, cancellationToken);
}

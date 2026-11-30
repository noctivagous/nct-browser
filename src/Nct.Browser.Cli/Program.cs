using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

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

Console.WriteLine("usage: Nct.Browser.Cli [demo | fetch <url> | render <file.png>]");
return 1;

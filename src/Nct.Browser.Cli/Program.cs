using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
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

Console.WriteLine("usage: Nct.Browser.Cli [demo | fetch <url>]");
return 1;

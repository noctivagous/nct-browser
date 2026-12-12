using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Security.Cryptography;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.IndexedDb;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Scheduling;
using Nct.Browser.Rendering;
using Nct.Browser.Rendering.Isolation;
using Nct.Layout.Browser;
using SkiaSharp;

internal partial class Program
{

    // Section 279: margin collapse-through of an empty first or last
    internal static async Task Section279()
    {
// Section 279: margin collapse-through of an empty first or last
// child (LED-129, the cppreference head zone; census tranche
// investigation (m)). CSS 2.1 section 8.3.1: an empty block's own
// top and bottom margins are adjoining, so when such a box leads
// (or trails) a parent's in-flow children, its FAR margin joins
// the collapsed margin that positions the parent, and the chain
// continues to the next sibling. Before: ChainMargin stopped at
// the first child's near margin, so the far margin applied
// nowhere -- on cppreference, #bodyContent sat at #content's
// content-box top + 8 (the padding) against Chrome's + 23.05: the
// 15.05 is #contentSub's margin-bottom (1.4em at its 10.752px
// font-size; the div is empty), collapsed through #bodyContent.
// Chrome 158 measures on the rig fixture (all eight arms matched
// to the pixel after the fix; before, arms A/B/C/F/H read the
// parent 15/5/15/10/15 too high and arm G's follower sat flush):
// A empty first child, bottom margin 15: parent at outer + 23
// (8 padding + 15), outer height 49. B top 10 + bottom 15: the
// max wins, parent at + 23. C nested empties (15 over 12):
// parent at + 23. D control, non-empty first child: parent at
// + 8, the 15 stays inside below the full child. E parent with a
// top border: parent at + 8, the margin inside at + 16. F parent
// margin-top 5 against the empty child's 15: parent at + 23.
// G empty LAST child, top margin 15: the follower stands 15 below
// the parent's bottom edge, the parent itself one line tall.
// H two consecutive empties (10, 15): parent at + 23. I the live
// shape at the live values: parent at + 23.05.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    bool Near279(double actual, double expected) => Math.Abs(actual - expected) <= 0.75;
    async Task<BrowserPageView> Load279(string page)
    {
        var fetch = new StorageFetcher();
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, networkGrant);
        await view.LoadBytesAsync(Encoding.UTF8.GetBytes(page));
        view.Relayout(1280, 800);
        return view;
    }
    (double X, double Y, double W, double H) Box279(BrowserPageView view, string id)
    {
        var node = view.Document!.Descendants(view.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = view.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box.X, box.Y, box.Width, box.Height);
    }
    var marginPage = """
        <!DOCTYPE html><html><head><meta charset="utf-8"></head>
        <body style="margin:0">
        <div id="outerA" style="padding:8px"><div id="parentA"><div id="emptyA" style="margin:0 0 15px 0"></div><div id="sibA">sibling A</div></div></div>
        <div id="outerB" style="padding:8px"><div id="parentB"><div id="emptyB" style="margin:10px 0 15px 0"></div><div id="sibB">sibling B</div></div></div>
        <div id="outerC" style="padding:8px"><div id="parentC"><div id="emptyC" style="margin:0 0 15px 0"><div id="emptyC2" style="margin:0 0 12px 0"></div></div><div id="sibC">sibling C</div></div></div>
        <div id="outerD" style="padding:8px"><div id="parentD"><div id="fullD" style="margin:0 0 15px 0">full D</div><div id="sibD">sibling D</div></div></div>
        <div id="outerE" style="padding:8px"><div id="parentE" style="border-top:1px solid black"><div id="emptyE" style="margin:0 0 15px 0"></div><div id="sibE">sibling E</div></div></div>
        <div id="outerF" style="padding:8px"><div id="parentF" style="margin-top:5px"><div id="emptyF" style="margin:0 0 15px 0"></div><div id="sibF">sibling F</div></div></div>
        <div id="outerG" style="padding:8px"><div id="parentG"><div id="sibG">sibling G</div><div id="emptyG" style="margin:15px 0 0 0"></div></div><div id="afterG">after G</div></div>
        <div id="outerH" style="padding:8px"><div id="parentH"><div id="emptyH1" style="margin:0 0 10px 0"></div><div id="emptyH2" style="margin:0 0 15px 0"></div><div id="sibH">sibling H</div></div></div>
        <div id="outerI" style="padding:8px;font-size:16px"><div id="parentI" style="font-size:80%"><div id="emptyI" style="font-size:84%;margin:0 0 1.4em 0"></div><div id="sibI">sibling I</div></div></div>
        </body></html>
        """;
    using var marginView = await Load279(marginPage);
    Check(Near279(Box279(marginView, "parentA").Y - Box279(marginView, "outerA").Y, 23) && Near279(Box279(marginView, "sibA").Y, Box279(marginView, "parentA").Y) && Near279(Box279(marginView, "outerA").H - Box279(marginView, "parentA").H, 31),
        "279: an empty first child's bottom margin collapses through and positions the parent (parent at +23, outer 31 taller than the parent; Chrome 23/49-family)");
    Check(Near279(Box279(marginView, "parentB").Y - Box279(marginView, "outerB").Y, 23),
        "279: the empty child's two margins collapse together and the larger wins (10 top, 15 bottom: parent at +23; Chrome 23)");
    Check(Near279(Box279(marginView, "parentC").Y - Box279(marginView, "outerC").Y, 23),
        "279: nested empties collapse through recursively (15 over 12: parent at +23; Chrome 23)");
    Check(Near279(Box279(marginView, "parentD").Y - Box279(marginView, "outerD").Y, 8) && Near279(Box279(marginView, "sibD").Y - Box279(marginView, "fullD").Y - Box279(marginView, "fullD").H, 15),
        "279: control -- a non-empty first child keeps its bottom margin inside the parent (parent at +8, sibling 15 below the full child; Chrome 8/15)");
    Check(Near279(Box279(marginView, "parentE").Y - Box279(marginView, "outerE").Y, 8) && Near279(Box279(marginView, "sibE").Y - Box279(marginView, "parentE").Y, 16),
        "279: a parent border blocks the collapse-through (parent at +8; the margin applies inside, sibling at +16; Chrome 8/16)");
    Check(Near279(Box279(marginView, "parentF").Y - Box279(marginView, "outerF").Y, 23),
        "279: the parent's own margin-top joins the same collapsed margin and loses to the empty child's 15 (5 against 15: parent at +23; Chrome 23)");
    Check(Near279(Box279(marginView, "afterG").Y - Box279(marginView, "parentG").Y - Box279(marginView, "parentG").H, 15) && Near279(Box279(marginView, "parentG").H, Box279(marginView, "sibG").H),
        "279: an empty LAST child's top margin collapses through the parent's bottom (follower 15 below the parent; the parent stays one line tall; Chrome 15)");
    Check(Near279(Box279(marginView, "parentH").Y - Box279(marginView, "outerH").Y, 23),
        "279: consecutive empty first children chain (10 then 15: parent at +23; Chrome 23)");
    Check(Near279(Box279(marginView, "parentI").Y - Box279(marginView, "outerI").Y, 23.05),
        "279: the cppreference head shape at its live values (empty child at 84% with a 1.4em bottom margin: parent at +23.05; Chrome 23.05)");
}
else Console.WriteLine("279: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }
}

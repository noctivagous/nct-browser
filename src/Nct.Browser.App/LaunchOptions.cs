using Nct.Browser.Rendering;

namespace Nct.Browser.App;

internal sealed record LaunchOptions(Uri? Url, bool Headless, string? Screenshot, string? Picture,
    string? Pdf, string? Report, string? Dom, string? Diagnostics, string? Log, int Width, bool Help,
    int Height, string? Layout, string? ChromeLayout, string? LayoutCompare, string? ChromePath, double LayoutTolerance,
    string SettleMode, int SettleTimeoutSeconds, string? SettleMarker, string? UserAgent,
    string? NctDumpInput, string? ChromeDumpInput, int LayoutMaxElements, string? StyleDump = null,
    ScreenshotMode ScreenshotMode = ScreenshotMode.FullDocument,
    string Shell = "light",
    bool Serve = false)
{
    internal static LaunchOptions Current { get; set; } = new(null, false, null, null, null, null, null, null, null, 1024, false,
        768, null, null, null, null, 1.0, "load", 30, null, null, null, null, 0);

    /// <summary>Second-shell selection (A7 seam): --shell light|skin,
    /// default light; the NCT_SHELL env var carries the same values
    /// and the explicit option wins. Invalid values throw, like
    /// every other launch-option validation.</summary>
    internal static string ResolveShell(string? shellOption, string? shellEnv)
    {
        if (shellOption is not null)
        {
            var normalized = shellOption.ToLowerInvariant();
            if (normalized is not ("light" or "skin")) throw new ArgumentException("--shell must be light or skin.");
            return normalized;
        }
        if (!string.IsNullOrEmpty(shellEnv))
        {
            var normalized = shellEnv!.ToLowerInvariant();
            if (normalized is not ("light" or "skin")) throw new ArgumentException("NCT_SHELL must be light or skin.");
            return normalized;
        }
        return "light";
    }
    internal const string Usage = "Usage: Nct.Browser.App [--url <http(s) URL> | --file <path> | <URL or path>] [--headless OUTPUT... [--width <pixels>] [--height <pixels>]]\n" +
        "OUTPUT: --screenshot <png|jpg|webp> --skp <file> --pdf <file> --report <json> --dom <file> --diagnostics <file> --log <file>\n" +
        "       --dump-styles <file> (sorted per-element computed styles, C1 dual-run oracle; off unless passed)\n" +
        "       --layout <json> (this browser's layout boxes, ALE snapshot format) --chrome-layout <json> (headless Chrome's, same format)\n" +
        "       --layout-compare <json> (both, joined per box with a verdict; exit 0 pass, 1 mismatch/partial, 2 invalid/incomplete/incomparable)\n" +
        "       [--chrome-path <chrome.exe>] [--layout-tolerance <px>] [--layout-max-elements <n; 0 = no cap>]\n" +
        "       [--settle <load|stable|marker|state>] [--settle-timeout <seconds>] [--settle-marker <js expression | css:<selector>>]\n" +
        "       [--user-agent <string>] (pin BOTH engines to this user agent, for served-state parity)\n" +
        "       [--shell <light|skin>] (which shell hosts the browser; default light; NCT_SHELL env, same values; option wins)\n" +
        "       [--screenshot-mode <viewport|full-document>] (which region --screenshot captures; default full-document)\n" +
        "       --layout-compare <json> --nct-dump <json> --chrome-dump <json> (offline: compare two existing dumps, no page load)\n" +
        "       --headless --serve [--url <initial URL>] [--width <pixels>] [--height <pixels>] (journey serve mode: no outputs;\n" +
        "       drive navigate/eval/click/key/text/screenshot through the opt-in debug server until the process is killed)\n" +
        "       Nct.Browser.App --help";

    internal static LaunchOptions Parse(string[] args)
    {
        string? source = null, screenshot = null, picture = null, pdf = null, report = null, dom = null, diagnostics = null, log = null;
        string? layout = null, chromeLayout = null, layoutCompare = null, chromePath = null, styleDump = null;
        string? settleMarker = null, userAgent = null, nctDumpInput = null, chromeDumpInput = null;
        string settleMode = "load";
        var screenshotMode = ScreenshotMode.FullDocument;
        bool screenshotModeSpecified = false;
        int settleTimeoutSeconds = 30, layoutMaxElements = 0;
        bool headless = false, help = false, widthSpecified = false, sourceIsFile = false, serve = false;
        string? shell = null;
        int width = 1024, height = 768;
        double layoutTolerance = 1.0;
        for (int i = 0; i < args.Length; i++)
        {
            string Value(string option) => ++i < args.Length ? args[i] : throw new ArgumentException($"{option} requires a value.");
            void Source(string value, bool file) { if (source is not null) throw new ArgumentException("Only one input may be provided."); source = value; sourceIsFile = file; }
            void Output(ref string? target, string option) { if (target is not null) throw new ArgumentException($"{option} may be specified only once."); target = Value(option); }
            switch (args[i])
            {
                case "--help": case "-h": help = true; break;
                case "--headless": headless = true; break;
                case "--serve": serve = true; break;
                case "--url": Source(Value("--url"), false); break;
                case "--file": Source(Value("--file"), true); break;
                case "--screenshot": Output(ref screenshot, "--screenshot"); break;
                case "--skp": Output(ref picture, "--skp"); break;
                case "--pdf": Output(ref pdf, "--pdf"); break;
                case "--report": Output(ref report, "--report"); break;
                case "--dom": Output(ref dom, "--dom"); break;
                case "--diagnostics": Output(ref diagnostics, "--diagnostics"); break;
                case "--log": Output(ref log, "--log"); break;
                case "--width":
                    widthSpecified = true;
                    if (!int.TryParse(Value("--width"), out width) || width is < 1 or > 8192) throw new ArgumentException("--width must be between 1 and 8192 pixels.");
                    break;
                case "--height":
                    widthSpecified = true;
                    if (!int.TryParse(Value("--height"), out height) || height is < 1 or > 8192) throw new ArgumentException("--height must be between 1 and 8192 pixels.");
                    break;
                case "--layout": Output(ref layout, "--layout"); break;
                case "--chrome-layout": Output(ref chromeLayout, "--chrome-layout"); break;
                case "--layout-compare": Output(ref layoutCompare, "--layout-compare"); break;
        case "--dump-styles": Output(ref styleDump, "--dump-styles"); break;
                case "--chrome-path": Output(ref chromePath, "--chrome-path"); break;
                case "--layout-tolerance":
                    if (!double.TryParse(Value("--layout-tolerance"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out layoutTolerance) || layoutTolerance < 0)
                        throw new ArgumentException("--layout-tolerance must be a non-negative number of pixels.");
                    break;
                case "--settle":
                    settleMode = Value("--settle").ToLowerInvariant();
                    if (settleMode is not ("load" or "stable" or "marker" or "state")) throw new ArgumentException("--settle must be load, stable, marker or state.");
                    break;
                case "--settle-timeout":
                    if (!int.TryParse(Value("--settle-timeout"), out settleTimeoutSeconds) || settleTimeoutSeconds is < 1 or > 600)
                        throw new ArgumentException("--settle-timeout must be between 1 and 600 seconds.");
                    break;
                case "--settle-marker": Output(ref settleMarker, "--settle-marker"); break;
                case "--user-agent": Output(ref userAgent, "--user-agent"); break;
                case "--nct-dump": Output(ref nctDumpInput, "--nct-dump"); break;
                case "--chrome-dump": Output(ref chromeDumpInput, "--chrome-dump"); break;
                case "--screenshot-mode":
                    screenshotModeSpecified = true;
                    screenshotMode = PageScreenshot.ParseMode(Value("--screenshot-mode"));
                    break;
                case "--shell":
                    if (shell is not null) throw new ArgumentException("--shell may be specified only once.");
                    shell = Value("--shell");
                    break;
                case "--layout-max-elements":
                    if (!int.TryParse(Value("--layout-max-elements"), out layoutMaxElements) || layoutMaxElements < 0)
                        throw new ArgumentException("--layout-max-elements must be a non-negative integer (0 = no cap).");
                    break;
                default:
                    if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option: {args[i]}");
                    Source(args[i], false); break;
            }
        }
        Uri? uri = null;
        if (source is not null)
        {
            if (sourceIsFile || !Uri.TryCreate(source, UriKind.Absolute, out uri)) uri = new Uri(Path.GetFullPath(source));
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && !uri.IsFile)
                throw new ArgumentException("Input must be an HTTP(S) URL or local file path.");
            if (uri.IsFile && !File.Exists(uri.LocalPath)) throw new ArgumentException($"Local file does not exist: {uri.LocalPath}");
        }
        var outputs = new[] { screenshot, picture, pdf, report, dom, diagnostics, log, layout, chromeLayout, layoutCompare, styleDump }.Where(x => x is not null).Select(x => Path.GetFullPath(x!)).ToArray();
        if (outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputs.Length) throw new ArgumentException("Output paths must be different.");
        if (uri?.IsFile == true && outputs.Contains(Path.GetFullPath(uri.LocalPath), StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("An output path cannot overwrite the input file.");
        if ((nctDumpInput is null) != (chromeDumpInput is null)) throw new ArgumentException("--nct-dump and --chrome-dump must be given together.");
        if (nctDumpInput is not null)
        {
            if (layoutCompare is null) throw new ArgumentException("--nct-dump/--chrome-dump require --layout-compare.");
            if (source is not null) throw new ArgumentException("--nct-dump/--chrome-dump replace the page input; do not also pass a URL or file.");
            foreach (var input in new[] { nctDumpInput!, chromeDumpInput! })
            {
                if (!File.Exists(input)) throw new ArgumentException($"Dump input does not exist: {input}");
                if (outputs.Contains(Path.GetFullPath(input), StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("A dump input cannot also be an output path.");
            }
            if (string.Equals(Path.GetFullPath(nctDumpInput!), Path.GetFullPath(chromeDumpInput!), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--nct-dump and --chrome-dump must be different files.");
        }
        if ((settleMode == "marker" || settleMode == "state") && settleMarker is null) throw new ArgumentException($"--settle {settleMode} requires --settle-marker.");
        if (screenshot is not null && !new[] { ".png", ".jpg", ".jpeg", ".webp" }.Contains(Path.GetExtension(screenshot), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Screenshot extension must be .png, .jpg, .jpeg, or .webp.");
        if (serve && !headless) throw new ArgumentException("--serve requires --headless.");
        if (serve && outputs.Length != 0) throw new ArgumentException("--serve takes no output options; drive it through the debug server instead.");
        if (serve && (nctDumpInput is not null || chromeDumpInput is not null)) throw new ArgumentException("--serve does not compare dumps; drop --nct-dump/--chrome-dump/--layout-compare.");
        if (!help && headless && !serve && ((uri is null && nctDumpInput is null) || outputs.Length == 0)) throw new ArgumentException("--headless requires an input and at least one output option.");
        if (!headless && (outputs.Length != 0 || widthSpecified || screenshotModeSpecified)) throw new ArgumentException("Output options, --width/--height and --screenshot-mode require --headless.");
        return new(uri, headless, screenshot, picture, pdf, report, dom, diagnostics, log, width, help,
            height, layout, chromeLayout, layoutCompare, chromePath, layoutTolerance,
            settleMode, settleTimeoutSeconds, settleMarker, userAgent, nctDumpInput, chromeDumpInput, layoutMaxElements, styleDump,
            screenshotMode, ResolveShell(shell, Environment.GetEnvironmentVariable("NCT_SHELL")), serve);
    }
}

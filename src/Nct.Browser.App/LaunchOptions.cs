namespace Nct.Browser.App;

internal sealed record LaunchOptions(Uri? Url, bool Headless, string? Screenshot, string? Picture,
    string? Pdf, string? Report, string? Dom, string? Diagnostics, string? Log, int Width, bool Help,
    int Height, string? Layout, string? ChromeLayout, string? LayoutCompare, string? ChromePath, double LayoutTolerance)
{
    internal static LaunchOptions Current { get; set; } = new(null, false, null, null, null, null, null, null, null, 1024, false,
        768, null, null, null, null, 1.0);
    internal const string Usage = "Usage: Nct.Browser.App [--url <http(s) URL> | --file <path> | <URL or path>] [--headless OUTPUT... [--width <pixels>] [--height <pixels>]]\n" +
        "OUTPUT: --screenshot <png|jpg|webp> --skp <file> --pdf <file> --report <json> --dom <file> --diagnostics <file> --log <file>\n" +
        "       --layout <json> (this browser's layout boxes, ALE snapshot format) --chrome-layout <json> (headless Chrome's, same format)\n" +
        "       --layout-compare <json> (both, joined per box with binary intersection results; exit 1 on disjoint/missing/out-of-tolerance)\n" +
        "       [--chrome-path <chrome.exe>] [--layout-tolerance <px>]\n" +
        "       Nct.Browser.App --help";

    internal static LaunchOptions Parse(string[] args)
    {
        string? source = null, screenshot = null, picture = null, pdf = null, report = null, dom = null, diagnostics = null, log = null;
        string? layout = null, chromeLayout = null, layoutCompare = null, chromePath = null;
        bool headless = false, help = false, widthSpecified = false, sourceIsFile = false;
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
                case "--chrome-path": Output(ref chromePath, "--chrome-path"); break;
                case "--layout-tolerance":
                    if (!double.TryParse(Value("--layout-tolerance"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out layoutTolerance) || layoutTolerance < 0)
                        throw new ArgumentException("--layout-tolerance must be a non-negative number of pixels.");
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
        var outputs = new[] { screenshot, picture, pdf, report, dom, diagnostics, log, layout, chromeLayout, layoutCompare }.Where(x => x is not null).Select(x => Path.GetFullPath(x!)).ToArray();
        if (outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputs.Length) throw new ArgumentException("Output paths must be different.");
        if (uri?.IsFile == true && outputs.Contains(Path.GetFullPath(uri.LocalPath), StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("An output path cannot overwrite the input file.");
        if (screenshot is not null && !new[] { ".png", ".jpg", ".jpeg", ".webp" }.Contains(Path.GetExtension(screenshot), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Screenshot extension must be .png, .jpg, .jpeg, or .webp.");
        if (!help && headless && (uri is null || outputs.Length == 0)) throw new ArgumentException("--headless requires an input and at least one output option.");
        if (!headless && (outputs.Length != 0 || widthSpecified)) throw new ArgumentException("Output options and --width/--height require --headless.");
        return new(uri, headless, screenshot, picture, pdf, report, dom, diagnostics, log, width, help,
            height, layout, chromeLayout, layoutCompare, chromePath, layoutTolerance);
    }
}

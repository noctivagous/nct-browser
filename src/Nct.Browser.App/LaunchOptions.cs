namespace Nct.Browser.App;

internal sealed record LaunchOptions(Uri? Url, bool Headless, string? Screenshot, int Width, bool Help)
{
    internal static LaunchOptions Current { get; set; } = new(null, false, null, 1024, false);
    internal const string Usage = "Usage: Nct.Browser.App [--url] <http(s) URL> [--headless --screenshot <file.png> [--width <pixels>]]\n       Nct.Browser.App --help";

    internal static LaunchOptions Parse(string[] args)
    {
        string? url = null, screenshot = null;
        bool headless = false, help = false, widthSpecified = false;
        int width = 1024;
        for (int i = 0; i < args.Length; i++)
        {
            string Value(string option) => ++i < args.Length ? args[i] : throw new ArgumentException($"{option} requires a value.");
            switch (args[i])
            {
                case "--help": case "-h": help = true; break;
                case "--headless": headless = true; break;
                case "--url": if (url is not null) throw new ArgumentException("Only one URL may be provided."); url = Value("--url"); break;
                case "--screenshot": if (screenshot is not null) throw new ArgumentException("Only one screenshot may be provided."); screenshot = Value("--screenshot"); break;
                case "--width":
                    widthSpecified = true;
                    if (!int.TryParse(Value("--width"), out width) || width is < 1 or > 8192) throw new ArgumentException("--width must be between 1 and 8192 pixels.");
                    break;
                default:
                    if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option: {args[i]}");
                    if (url is not null) throw new ArgumentException("Only one URL may be provided.");
                    url = args[i]; break;
            }
        }
        Uri? uri = null;
        if (url is not null && (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
            throw new ArgumentException("URL must be an absolute HTTP or HTTPS URL.");
        if (!help && headless && (uri is null || string.IsNullOrWhiteSpace(screenshot))) throw new ArgumentException("--headless requires a URL and --screenshot <file.png>.");
        if (!headless && (screenshot is not null || widthSpecified)) throw new ArgumentException("--screenshot and --width require --headless.");
        return new(uri, headless, screenshot, width, help);
    }
}

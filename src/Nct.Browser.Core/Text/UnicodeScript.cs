using System.Runtime.InteropServices;

namespace Nct.Browser.Core.Text;

/// <summary>
/// The Unicode script property, from ICU's uscript in the inbox
/// icuuc.dll — the same maintained implementation the bidi resolver
/// uses, so script itemization and bidi levels come from one source.
/// The constants are ICU's UScriptCode values for the scripts the
/// font fallback itemizer branches on; the CLI's fallbackprobe verb
/// prints code/name pairs for known characters, so a wrong constant
/// would show up there as a wrong name rather than silently
/// misclassifying text.
/// </summary>
public static class UnicodeScript
{
    public const int Common = 0;      // USCRIPT_COMMON: punctuation, digits, symbols
    public const int Inherited = 1;   // USCRIPT_INHERITED: combining marks
    public const int Arabic = 2;
    public const int Cyrillic = 8;
    public const int Greek = 14;
    public const int Han = 17;
    public const int Hangul = 18;
    public const int Hebrew = 19;
    public const int Hiragana = 20;
    public const int Katakana = 22;
    public const int Latin = 25;

    public static bool IsAvailable { get; } = Probe();

    private static bool Probe()
    {
        try
        {
            return NativeLibrary.TryLoad("icuuc", typeof(UnicodeScript).Assembly, null, out var handle)
                && handle != IntPtr.Zero
                && NativeLibrary.TryGetExport(handle, "uscript_getScript", out _);
        }
        catch { return false; }
    }

    /// <summary>The script code of one codepoint; Common when ICU is
    /// unavailable or does not know the character (the caller's
    /// neutral handling then applies).</summary>
    public static int GetScript(int codepoint)
    {
        if (!IsAvailable) return Common;
        int error = 0;
        var script = uscript_getScript(codepoint, ref error);
        return error <= 0 && script >= 0 ? script : Common;
    }

    /// <summary>ICU's long name for a script code ("Hiragana",
    /// "Han", …) — diagnostics and probe output.</summary>
    public static string GetName(int script)
    {
        if (!IsAvailable) return $"script {script}";
        var name = uscript_getName(script);
        return name == IntPtr.Zero ? $"script {script}" : Marshal.PtrToStringUTF8(name) ?? $"script {script}";
    }

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern int uscript_getScript(int codepoint, ref int errorCode);

    [DllImport("icuuc", ExactSpelling = true)]
    private static extern IntPtr uscript_getName(int scriptCode);
}

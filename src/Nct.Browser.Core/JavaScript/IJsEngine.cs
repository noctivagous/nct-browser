namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// The script-engine seam. JavaScriptCore is the chosen engine; keeping every
/// script call behind this interface means the binding can land (or a managed
/// fallback can stand in) without touching the document or session code.
/// </summary>
public interface IJsEngine : IDisposable
{
    object? Evaluate(string script);
}

/// <summary>JavaScriptCore (WinCairo) binding placeholder; throws until the native library is configured.</summary>
public sealed class JavaScriptCoreEngine : IJsEngine
{
    public static bool IsAvailable => false;
    public object? Evaluate(string script) =>
        throw new NotSupportedException("The JavaScriptCore native library is not configured in this build. See docs/ARCHITECTURE.md.");
    public void Dispose() { }
}

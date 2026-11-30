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


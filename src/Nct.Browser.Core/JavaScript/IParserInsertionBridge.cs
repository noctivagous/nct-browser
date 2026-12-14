namespace Nct.Browser.Core.JavaScript;

/// <summary>The host side of document.write/writeln during parsing.
/// The bindings never touch the parser: they hand the written markup
/// to the bridge, which inserts it as an input frame above the
/// suspended original frame when a streaming import is active and
/// ignores it (with a host diagnostic) otherwise. A null bridge
/// leaves write uninstalled, like fetch without a network bridge.
/// All bridge failures surface as script diagnostics through the
/// bindings' Guard; cancellation never crosses the script boundary
/// as an exception (the drain abandons quietly and the navigation
/// aborts at its own token check).</summary>
public interface IParserInsertionBridge
{
    /// <summary>Inserts written markup at the parser frontier.</summary>
    void Write(string html);
}

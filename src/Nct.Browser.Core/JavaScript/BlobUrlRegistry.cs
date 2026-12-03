namespace Nct.Browser.Core.JavaScript;

/// <summary>The page-scoped blob URL store. The page context owns one:
/// createObjectURL mints entries, revokeObjectURL removes them, and
/// disposing the context clears them all, so a torn-down page's URLs
/// stop resolving. The host bridge resolves blob: URLs against this
/// same store, so fetch() and XHR ride the same lifetimes.</summary>
public interface IBlobUrlRegistry
{
    string Create(byte[] data, string type, string origin);
    bool Revoke(string url);
    bool TryGet(string url, out byte[] data, out string type);
}

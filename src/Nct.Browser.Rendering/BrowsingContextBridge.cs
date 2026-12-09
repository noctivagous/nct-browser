using Nct.Browser.Core.JavaScript;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

// ---- Pilot browsing-context backend (iframes block-out) --------------
//
// IBrowsingContextBridge over the pilot's PageContext records: the
// same-origin policy, the ChildFrames store, and the frame
// diagnostics, with no realm anywhere. The view's collection pass keeps
// owning the transport (fetch, parse, sheet collection) and reports
// through this backend, so a future realm backend can take over
// loading without the surface changing shape.

/// <summary>The pilot backend: same-origin children load through the
/// parent's checked transport; cross-origin children (and a frame
/// aimed at its own page URL) are refused with a diagnostic and left
/// empty. Child scripts never run here either way -- there is no realm
/// behind these records, so script suppression is the de-facto state
/// rather than an enforced sandbox flag (checklist flags F1/F3).</summary>
internal sealed class BrowsingContextBridge(PageContext context) : IBrowsingContextBridge
{
    public string Name => "pilot";

    public bool PermitsNavigation(Uri baseUri, Uri target, out string? refusalReason)
    {
        // Spec (navigate an iframe or frame, step 3): a frame aimed
        // at its own page URL (fragments excluded) is not navigated.
        // The pilot has one level of frames, so the page URL is the
        // whole ancestor chain; without this a page embedding itself
        // would collect itself once per navigation.
        if (UriEqualsExcludingFragment(baseUri, target))
        {
            refusalReason = $"iframe not loaded (a frame is not navigated to its own page URL: {target})";
            return false;
        }
        if (!PageOrigin.SameOrigin(baseUri, target))
        {
            refusalReason = $"iframe not loaded (cross-origin frames are outside the pilot): {target}";
            return false;
        }
        refusalReason = null;
        return true;
    }

    public void StoreChild(string iframeNodeId, Uri uri, BrowserDocument document, List<CssStylesheet> sheets)
    {
        lock (context.ResourceGate)
        {
            context.ChildFrames[iframeNodeId] = new ChildFrame { Uri = uri, Document = document, Sheets = sheets };
            context.FrameRevision++;
        }
    }

    public bool TryGetChildDocument(string iframeNodeId, out BrowserDocument? document)
    {
        lock (context.ResourceGate)
        {
            if (context.ChildFrames.TryGetValue(iframeNodeId, out var frame))
            {
                document = frame.Document;
                return true;
            }
        }
        document = null;
        return false;
    }

    public bool TryGetChildUri(string iframeNodeId, out Uri? uri)
    {
        lock (context.ResourceGate)
        {
            if (context.ChildFrames.TryGetValue(iframeNodeId, out var frame))
            {
                uri = frame.Uri;
                return true;
            }
        }
        uri = null;
        return false;
    }

    public bool RemoveChild(string iframeNodeId)
    {
        lock (context.ResourceGate)
        {
            if (!context.ChildFrames.Remove(iframeNodeId)) return false;
            context.FrameRevision++;
            return true;
        }
    }

    public void DiscardChildren()
    {
        lock (context.ResourceGate)
        {
            if (context.ChildFrames.Count == 0) return;
            context.ChildFrames.Clear();
            context.FrameRevision++;
        }
    }

    public void Diagnose(string message)
    {
        lock (context.ResourceGate) context.FrameDiagnostics.Add(message);
    }

    public int ChildCount
    {
        get { lock (context.ResourceGate) return context.ChildFrames.Count; }
    }

    public IReadOnlyList<string> Diagnostics
    {
        get { lock (context.ResourceGate) return context.FrameDiagnostics.ToList(); }
    }

    private static bool UriEqualsExcludingFragment(Uri a, Uri b) =>
        // GetLeftPart(Query) keeps scheme/host/path/query and drops
        // the fragment; the Uri parser already normalizes scheme
        // and host case, so an ordinal compare is URL-equality
        // minus fragments, per the navigate-an-iframe step.
        string.Equals(a.GetLeftPart(UriPartial.Query), b.GetLeftPart(UriPartial.Query), StringComparison.Ordinal);
}

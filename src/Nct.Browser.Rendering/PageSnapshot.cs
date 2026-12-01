namespace Nct.Browser.Rendering;

/// <summary>
/// The typed identity of one published layout: which navigation
/// produced it (Generation, Uri), from which inputs (DocumentVersion
/// — the document's mutation counter; StyleRevision / ImageRevision
/// — the context's resource collection counters), at which viewport,
/// and what it contains (ContentHeight, FragmentCount, LineCount,
/// Diagnostics). Painting, hit testing and the debug surfaces all
/// read the same LayoutResult this snapshot describes, so a snapshot
/// whose fields match the live layout proves they are looking at
/// the same page.
///
/// Coordinates are CSS pixels in page space: the origin is the
/// document's top-left, x grows right, y grows down, and there is
/// no scroll offset inside the view — the shell's ScrollView owns
/// scrolling and converts its tap coordinates into this space
/// before hit testing. The snapshot is valid while the context it
/// names is the view's current context; a newer navigation replaces
/// it wholesale (the previous page's snapshot is preserved until
/// the new one publishes — a failed navigation changes nothing).
/// </summary>
public sealed record PageSnapshot(
    int Generation,
    string? Uri,
    long DocumentVersion,
    int StyleRevision,
    int ImageRevision,
    double ViewportWidth,
    double ViewportHeight,
    double ContentHeight,
    int FragmentCount,
    int LineCount,
    IReadOnlyList<string> Diagnostics);

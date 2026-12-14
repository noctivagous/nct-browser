using System.Text;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.Lexbor;

/// <summary>
/// Retained native-tree shadow driven by a streaming session's buffered
/// journal. It owns only managed values and opaque identities. This is
/// deliberately separate from the browser mirror: replaying parser edits
/// directly into that mirror would change its checkpoint ordering semantics.
/// </summary>
internal sealed class LexborJournalTree : IStreamingSnapshotView
{
    sealed class Attribute(ulong id, byte[] name, byte[] value)
    {
        public ulong Id = id;
        public byte[] Name = name, Value = value;
    }

    sealed class Node(ulong id, int kind, int ns, byte[] name)
    {
        public ulong Id = id;
        public int Kind = kind, Namespace = ns;
        public byte[] Name = name;
        public List<byte> Text = [];
        public List<Attribute> Attributes = [];
        public Node? Parent, TemplateContent;
        public ChildOrder Children = new();
        public ChildLink? Link;
        public bool Visible;
        public long Ordinal;
        public bool SeenInSnapshot;
        public long FirstVisibleBatch;
    }

    // An implicit treap retains native sibling order and supports a child's
    // rank, insertion and removal without scanning previously parsed
    // siblings. SnapshotWeight excludes nodes the native snapshot walk skips.
    sealed class ChildLink(Node value, ulong priority, int weight, int reconciliationWeight)
    {
        public Node Value = value;
        public ulong Priority = priority;
        public int Weight = weight, Size = 1, SnapshotWeight = weight;
        public int ReconciliationWeight = reconciliationWeight, ReconciliationSum = reconciliationWeight;
        public ChildLink? Left, Right, Up;
    }

    sealed class ChildOrder
    {
        static long serial;
        ChildLink? root;
        static int Size(ChildLink? link) => link?.Size ?? 0;
        static int Weight(ChildLink? link) => link?.SnapshotWeight ?? 0;
        static int ReconciliationWeight(ChildLink? link) => link?.ReconciliationSum ?? 0;
        static ulong Priority()
        {
            unchecked
            {
                ulong x = (ulong)Interlocked.Increment(ref serial) + 0x9e3779b97f4a7c15UL;
                x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9UL;
                x = (x ^ (x >> 27)) * 0x94d049bb133111ebUL;
                return x ^ (x >> 31);
            }
        }
        static void Fix(ChildLink link)
        {
            link.Size = checked(1 + Size(link.Left) + Size(link.Right));
            link.SnapshotWeight = checked(link.Weight + Weight(link.Left) + Weight(link.Right));
            link.ReconciliationSum = checked(link.ReconciliationWeight + ReconciliationWeight(link.Left) + ReconciliationWeight(link.Right));
            if (link.Left is not null) link.Left.Up = link;
            if (link.Right is not null) link.Right.Up = link;
        }
        static ChildLink? Merge(ChildLink? left, ChildLink? right)
        {
            if (left is null) { if (right is not null) right.Up = null; return right; }
            if (right is null) { left.Up = null; return left; }
            if (left.Priority >= right.Priority)
            {
                left.Right = Merge(left.Right, right); Fix(left); left.Up = null; return left;
            }
            right.Left = Merge(left, right.Left); Fix(right); right.Up = null; return right;
        }
        static void Split(ChildLink? link, int count, out ChildLink? left, out ChildLink? right)
        {
            if (link is null) { left = right = null; return; }
            int before = Size(link.Left);
            if (count <= before)
            {
                Split(link.Left, count, out left, out var remainder);
                link.Left = remainder; Fix(link); link.Up = null; right = link;
                if (left is not null) left.Up = null;
            }
            else
            {
                Split(link.Right, count - before - 1, out var prefix, out right);
                link.Right = prefix; Fix(link); link.Up = null; left = link;
                if (right is not null) right.Up = null;
            }
        }
        int Rank(ChildLink link, int mode)
        {
            int rank = mode == 0 ? Size(link.Left) : mode == 1 ? Weight(link.Left) : ReconciliationWeight(link.Left);
            var cursor = link;
            while (cursor.Up is { } parent)
            {
                if (ReferenceEquals(parent.Right, cursor))
                    rank = checked(rank + (mode == 0 ? Size(parent.Left) + 1 : mode == 1
                        ? Weight(parent.Left) + parent.Weight : ReconciliationWeight(parent.Left) + parent.ReconciliationWeight));
                cursor = parent;
            }
            if (!ReferenceEquals(cursor, root)) throw new InvalidOperationException("Journal child link belongs to another parent.");
            return rank;
        }
        public int SnapshotRank(ChildLink link) => Rank(link, 1);
        public int ReconciliationRank(ChildLink link) => Rank(link, 2);
        public ChildLink Add(Node node, ChildLink? reference, int weight, int reconciliationWeight)
        {
            int index = reference is null ? Size(root) : Rank(reference, 0);
            var link = new ChildLink(node, Priority(), weight, reconciliationWeight);
            Split(root, index, out var left, out var right);
            root = Merge(Merge(left, link), right);
            return link;
        }
        public void Remove(ChildLink link)
        {
            int index = Rank(link, 0);
            Split(root, index, out var left, out var rest);
            Split(rest, 1, out var item, out var right);
            if (!ReferenceEquals(item, link)) throw new InvalidOperationException("Journal child removal lost its identity.");
            root = Merge(left, right);
            link.Left = link.Right = link.Up = null;
            Fix(link);
        }
        public IEnumerable<Node> Ordered(bool reverse = false)
        {
            var pending = new Stack<ChildLink>();
            var cursor = root;
            while (cursor is not null || pending.Count != 0)
            {
                while (cursor is not null) { pending.Push(cursor); cursor = reverse ? cursor.Right : cursor.Left; }
                cursor = pending.Pop();
                yield return cursor.Value;
                cursor = reverse ? cursor.Left : cursor.Right;
            }
        }
        public static ChildLink? Adjacent(ChildLink link, bool next)
        {
            var cursor = next ? link.Right : link.Left;
            if (cursor is not null)
            {
                while ((next ? cursor.Left : cursor.Right) is { } child) cursor = child;
                return cursor;
            }
            cursor = link;
            while (cursor.Up is { } parent)
            {
                if (ReferenceEquals(next ? parent.Left : parent.Right, cursor)) return parent;
                cursor = parent;
            }
            return null;
        }
    }

    internal sealed record Delta(IReadOnlySet<ulong> Nodes, IReadOnlySet<ulong> Parents, bool AppendOnly,
        IReadOnlyList<LexborStreamingParser.SnapshotNode> Added, IReadOnlyList<LexborStreamingParser.SnapshotNode> TextChanged,
        bool ParentAppend, IReadOnlyList<LexborStreamingParser.SnapshotNode> ParentAdded,
        IReadOnlyList<LexborStreamingParser.SnapshotNode> ParentTextChanged);

    readonly Dictionary<ulong, Node> nodes = [];
    readonly Node detached = new(0, -1, 0, []);
    readonly Node document;
    public ulong DocumentId => document.Id;
    Node visibleTail;
    long nextOrdinal;
    bool appendEligible = true;
    long batchSequence;
    bool parentAppendEligible = true;

    /// <summary>Construct before the first feed, from the session's initial
    /// document-only snapshot. Attribute identities cannot be recovered
    /// from a later snapshot, so a later baseline is rejected.</summary>
    public LexborJournalTree(IReadOnlyList<LexborStreamingParser.SnapshotNode> baseline)
    {
        if (baseline.Count != 1 || baseline[0].Kind != 0 || baseline[0].Parent != 0 || baseline[0].Id == 0 || baseline[0].Attrs.Count != 0)
            throw new InvalidOperationException("A journal tree requires the initial document-only snapshot.");
        var root = baseline[0];
        document = new Node(root.Id, 0, root.Ns, Encoding.UTF8.GetBytes(root.Name));
        document.Text.AddRange(Encoding.UTF8.GetBytes(root.Text));
        document.Visible = true;
        document.SeenInSnapshot = true;
        visibleTail = document;
        nodes.Add(document.Id, document);
        Attach(detached, document, null);
    }

    static void Unlink(Node node)
    {
        var parent = node.Parent;
        if (parent is null) return;
        if (node.Link is null)
            throw new InvalidOperationException("Journal tree has an invalid child link.");
        parent.Children.Remove(node.Link);
        if (ReferenceEquals(parent.TemplateContent, node)) parent.TemplateContent = null;
        node.Parent = null;
        node.Link = null;
    }

    static void Attach(Node parent, Node node, Node? reference)
    {
        for (Node? cursor = parent; cursor is not null; cursor = cursor.Parent)
            if (ReferenceEquals(cursor, node)) throw new InvalidOperationException("Journal insertion would create a cycle.");
        Unlink(node);
        if (reference is not null && (!ReferenceEquals(reference.Parent, parent) || reference.Link is null))
            throw new InvalidOperationException("Journal insertion reference is not a child of its parent.");
        node.Parent = parent;
        int weight = parent.Kind == 2 ? (node.Kind == 11 ? 1 : 0)
            : (parent.Kind is 0 or 1 or 11) && (node.Kind is 1 or 2 or 3 or 4 or 5) ? 1 : 0;
        int reconciliationWeight = (parent.Kind is 0 or 1 or 11) && (node.Kind is 1 or 2 or 3 or 4) ? 1 : 0;
        node.Link = parent.Children.Add(node, reference?.Link, weight, reconciliationWeight);
    }

    Node Find(ulong id) => nodes.TryGetValue(id, out var node)
        ? node : throw new InvalidOperationException("Journal references an unknown native identity.");

    /// <summary>Apply one complete post-feed batch. The returned identities
    /// are conservative dirty sets, not yet a browser-mirror worklist. On
    /// malformed or incomplete input this instance must be abandoned.</summary>
    public Delta Apply(IReadOnlyList<LexborStreamingParser.StreamChange> changes)
    {
        var dirty = new HashSet<ulong>();
        var parents = new HashSet<ulong>();
        var added = new List<Node>();
        var changedText = new SortedDictionary<long, Node>();
        var parentAdded = new List<Node>();
        var parentText = new Dictionary<ulong, Node>();
        long batch = checked(++batchSequence);
        long priorOrdinal = nextOrdinal;
        bool IsTailAncestor(Node parent)
        {
            for (Node? cursor = visibleTail; cursor is not null; cursor = cursor.Parent)
                if (ReferenceEquals(cursor, parent)) return true;
            return false;
        }
        void MakeVisible(Node first)
        {
            var stack = new Stack<Node>();
            stack.Push(first);
            while (appendEligible && stack.Count != 0)
            {
                var node = stack.Pop();
                if (node.Visible || node.Kind is not (1 or 3 or 4 or 5)) { appendEligible = false; break; }
                node.Visible = true;
                node.Ordinal = checked(++nextOrdinal);
                visibleTail = node;
                added.Add(node);
                if (node.Kind == 1)
                    foreach (var child in node.Children.Ordered(reverse: true)) stack.Push(child);
            }
        }
        void MakeParentVisible(Node first)
        {
            var stack = new Stack<Node>();
            stack.Push(first);
            while (parentAppendEligible && stack.Count != 0)
            {
                var node = stack.Pop();
                if (!IsSnapshotVisible(node)) continue;
                if (node.SeenInSnapshot)
                {
                    if (node.FirstVisibleBatch != batch) parentAppendEligible = false;
                    continue;
                }
                node.SeenInSnapshot = true;
                node.FirstVisibleBatch = batch;
                parentAdded.Add(node);
                if (node.Kind == 2)
                {
                    if (node.TemplateContent is not null) stack.Push(node.TemplateContent);
                }
                else if (node.Kind is 1 or 11)
                    foreach (var child in node.Children.Ordered(reverse: true)) stack.Push(child);
            }
        }
        foreach (var change in changes)
        {
            var id = change.Node;
            if (id == 0) throw new InvalidOperationException("Journal node identity is zero.");
            switch (change.Kind)
            {
                case LexborStreamingParser.StreamChangeKind.Create:
                {
                    if (nodes.ContainsKey(id)) throw new InvalidOperationException("Journal reused a live native identity.");
                    var node = new Node(id, change.NodeKind, change.Namespace,
                        change.NodeKind == 11 ? "#template-content"u8.ToArray() : [.. change.Name]);
                    nodes.Add(id, node);
                    dirty.Add(id);
                    if (node.Kind is not (1 or 3 or 4 or 5)) appendEligible = false;
                    if (change.Parent != 0)
                    {
                        var host = Find(change.Parent);
                        if (node.Kind != 11 || host.Kind != 2 || host.TemplateContent is not null)
                            throw new InvalidOperationException("Journal template content has an invalid host.");
                        Attach(host, node, null);
                        host.TemplateContent = node;
                        parents.Add(host.Id);
                        if (parentAppendEligible && IsSnapshotVisible(node)) MakeParentVisible(node);
                    }
                    else Attach(detached, node, null);
                    break;
                }
                case LexborStreamingParser.StreamChangeKind.Destroy:
                {
                    // Attribute identities also reach the generic Lexbor
                    // destructor; they are not tree nodes in the shadow.
                    if (!nodes.Remove(id, out var node)) break;
                    if (ReferenceEquals(node, document)) throw new InvalidOperationException("Journal destroyed the document root.");
                    if (node.Visible) appendEligible = false;
                    if (parentAppendEligible && IsSnapshotVisible(node)) parentAppendEligible = false;
                    if (node.Parent is not null) parents.Add(node.Parent.Id);
                    Unlink(node);
                    dirty.Add(id);
                    break;
                }
                case LexborStreamingParser.StreamChangeKind.Insert:
                {
                    var node = Find(id);
                    var parent = change.Parent == 0 ? detached : Find(change.Parent);
                    var reference = change.Reference == 0 ? null : Find(change.Reference);
                    if (node.Visible) appendEligible = false;
                    if (parentAppendEligible && IsSnapshotVisible(node)) parentAppendEligible = false;
                    if (parentAppendEligible && IsSnapshotVisible(parent) && (parent.Kind is 0 or 1 or 11) && reference is not null)
                        parentAppendEligible = false;
                    bool becomesVisible = appendEligible && parent.Visible && !ReferenceEquals(parent, detached);
                    if (becomesVisible && (reference is not null || parent.Kind is not (0 or 1) || !IsTailAncestor(parent)))
                    { appendEligible = false; becomesVisible = false; }
                    if (node.Parent is not null) parents.Add(node.Parent.Id);
                    if (node.Kind is 3 or 4) node.Text = [.. change.Value];
                    Attach(parent, node, reference);
                    if (becomesVisible) MakeVisible(node);
                    if (parentAppendEligible && IsSnapshotVisible(node)) MakeParentVisible(node);
                    dirty.Add(id); parents.Add(parent.Id);
                    break;
                }
                case LexborStreamingParser.StreamChangeKind.Remove:
                {
                    var node = Find(id);
                    if ((node.Parent?.Id ?? 0) != change.Parent)
                        throw new InvalidOperationException("Journal removal parent differs from retained state.");
                    if (node.Visible) appendEligible = false;
                    if (parentAppendEligible && IsSnapshotVisible(node)) parentAppendEligible = false;
                    if (node.Parent is not null) parents.Add(node.Parent.Id);
                    Unlink(node); Attach(detached, node, null); dirty.Add(id);
                    break;
                }
                case LexborStreamingParser.StreamChangeKind.Attributes:
                {
                    var node = Find(id);
                    if (node.Visible && node.Ordinal <= priorOrdinal) appendEligible = false;
                    if (parentAppendEligible && IsSnapshotVisible(node) && node.FirstVisibleBatch != batch) parentAppendEligible = false;
                    if (change.Reference == 0 || node.Attributes.Any(a => a.Id == change.Reference))
                        throw new InvalidOperationException("Journal attribute identity is invalid or duplicated.");
                    node.Attributes.Add(new Attribute(change.Reference, [.. change.Name], [.. change.Value]));
                    dirty.Add(id);
                    break;
                }
                case LexborStreamingParser.StreamChangeKind.AttributeRemove:
                {
                    var node = Find(id);
                    if (node.Visible && node.Ordinal <= priorOrdinal) appendEligible = false;
                    if (parentAppendEligible && IsSnapshotVisible(node) && node.FirstVisibleBatch != batch) parentAppendEligible = false;
                    int at = node.Attributes.FindIndex(a => a.Id == change.Reference);
                    if (at < 0) throw new InvalidOperationException("Journal removed an unknown attribute.");
                    node.Attributes.RemoveAt(at); dirty.Add(id);
                    break;
                }
                case LexborStreamingParser.StreamChangeKind.Text:
                {
                    var node = Find(id);
                    if (node.Kind != 3) throw new InvalidOperationException("Journal appended text to a non-text node.");
                    node.Text.AddRange(change.Value); dirty.Add(id);
                    if (appendEligible && node.Visible && node.Ordinal <= priorOrdinal) changedText[node.Ordinal] = node;
                    if (parentAppendEligible && IsSnapshotVisible(node) && node.FirstVisibleBatch != batch) parentText[id] = node;
                    break;
                }
                default: throw new InvalidOperationException("Unknown native journal operation.");
            }
        }
        if (parentAppendEligible && !appendEligible)
        {
            parentAdded.Sort((a, b) => CompareSnapshotOrder(a.Id, b.Id));
        }
        List<Node> orderedParentText = parentAppendEligible ? parentText.Values.ToList() : [];
        if (parentAppendEligible && orderedParentText.Count > 1)
            orderedParentText.Sort((a, b) => CompareSnapshotOrder(a.Id, b.Id));
        return new Delta(dirty, parents, appendEligible,
            appendEligible ? added.Select(n => Record(n, n.Parent?.Id ?? 0)).ToArray() : [],
            appendEligible ? changedText.Values.Select(n => Record(n, n.Parent?.Id ?? 0)).ToArray() : [],
            parentAppendEligible,
            parentAppendEligible ? (appendEligible ? added : parentAdded).Select(n => Record(n, n.Parent?.Id ?? 0)).ToArray() : [],
            parentAppendEligible ? orderedParentText.Select(n => Record(n, n.Parent?.Id ?? 0)).ToArray() : []);
    }

    static string Decode(IEnumerable<byte> bytes) => Encoding.UTF8.GetString(bytes.TakeWhile(b => b != 0).ToArray());
    static LexborStreamingParser.SnapshotNode Record(Node node, ulong parent) =>
        new(node.Id, parent, node.Kind, Decode(node.Name), Decode(node.Text), node.Namespace,
            node.Attributes.Select(a => (Decode(a.Name), Decode(a.Value))).ToList());

    // Native snapshot traversal treats template contents specially and
    // skips unsupported nodes rather than following their descendants.
    // Determine visibility from retained links, including nodes that were
    // detached or whose parent identity was later reused.
    bool IsSnapshotVisible(Node node)
    {
        while (!ReferenceEquals(node, document))
        {
            if (node.Kind is not (1 or 2 or 3 or 4 or 5 or 11)) return false;
            var parent = node.Parent;
            if (parent is null || ReferenceEquals(parent, detached)) return false;
            if (parent.Kind == 2)
            {
                if (node.Kind != 11 || !ReferenceEquals(parent.TemplateContent, node)) return false;
            }
            else if (parent.Kind is 0 or 1 or 11)
            {
                if (node.Kind == 11 || (parent.Kind == 0 && !ReferenceEquals(parent, document))) return false;
            }
            else return false;
            node = parent;
        }
        return nodes.TryGetValue(document.Id, out var root) && ReferenceEquals(root, document);
    }

    /// <summary>Look up a live record as it appears in the current native
    /// snapshot, without enumerating unrelated parts of the retained tree.</summary>
    public bool TryGetSnapshotRecord(ulong id, out LexborStreamingParser.SnapshotNode? record)
    {
        if (nodes.TryGetValue(id, out var node) && IsSnapshotVisible(node))
        {
            record = Record(node, ReferenceEquals(node, document) ? 0 : node.Parent!.Id);
            return true;
        }
        record = null;
        return false;
    }

    public bool TryGetRecord(ulong id, out SnapshotRecord record)
    {
        if (TryGetSnapshotRecord(id, out var node) && node is not null)
        {
            record = new SnapshotRecord(node.Id, node.Parent, node.Kind, node.Name, node.Text, node.Ns, node.Attrs);
            return true;
        }
        record = default;
        return false;
    }

    /// <summary>Return the snapshot-visible direct children in native order.
    /// A template exposes its content fragment, not its physical children.</summary>
    public IReadOnlyList<ulong> SnapshotChildren(ulong parentId)
    {
        if (!nodes.TryGetValue(parentId, out var parent) || !IsSnapshotVisible(parent)) return [];
        if (parent.Kind == 2)
            return parent.TemplateContent is { } content && IsSnapshotVisible(content) ? [content.Id] : [];
        if (parent.Kind is not (0 or 1 or 11)) return [];
        return parent.Children.Ordered().Where(IsSnapshotVisible).Select(n => n.Id).ToArray();
    }

    /// <summary>Find the snapshot-visible parent and adjacent siblings
    /// without materializing the parent's whole child list. Zero denotes
    /// the document boundary or a missing adjacent sibling.</summary>
    public bool TryGetSnapshotNeighbours(ulong id, out ulong parent, out ulong previous, out ulong next)
    {
        parent = previous = next = 0;
        if (!nodes.TryGetValue(id, out var node) || !IsSnapshotVisible(node)) return false;
        if (ReferenceEquals(node, document)) return true;
        var owner = node.Parent!;
        parent = owner.Id;
        if (owner.Kind == 2) return true; // only its content fragment is visible
        if (node.Link is null) throw new InvalidOperationException("Visible journal node has no child link.");
        for (var cursor = ChildOrder.Adjacent(node.Link, false); cursor is not null; cursor = ChildOrder.Adjacent(cursor, false))
            if (IsSnapshotVisible(cursor.Value)) { previous = cursor.Value.Id; break; }
        for (var cursor = ChildOrder.Adjacent(node.Link, true); cursor is not null; cursor = ChildOrder.Adjacent(cursor, true))
            if (IsSnapshotVisible(cursor.Value)) { next = cursor.Value.Id; break; }
        return true;
    }

    /// <summary>Return a visible node's index among snapshot-visible
    /// siblings using retained subtree weights rather than a sibling scan.</summary>
    public bool TryGetSnapshotIndex(ulong id, out int index)
    {
        index = 0;
        if (!nodes.TryGetValue(id, out var node) || !IsSnapshotVisible(node)) return false;
        if (ReferenceEquals(node, document) || node.Parent!.Kind == 2) return true;
        if (node.Link is null) throw new InvalidOperationException("Visible journal node has no child link.");
        index = node.Parent.Children.SnapshotRank(node.Link);
        return true;
    }

    /// <summary>Return the target index used by mirror reconciliation,
    /// which excludes doctype and fragment records from sibling counts.</summary>
    public bool TryGetReconciliationIndex(ulong id, out int index)
    {
        index = 0;
        if (!nodes.TryGetValue(id, out var node) || !IsSnapshotVisible(node) || node.Kind is not (1 or 2 or 3 or 4)) return false;
        if (node.Parent is null || node.Parent.Kind == 2 || node.Link is null) return false;
        index = node.Parent.Children.ReconciliationRank(node.Link);
        return true;
    }

    /// <summary>Compare two visible identities in native snapshot preorder
    /// using their ancestor paths and retained sibling ranks.</summary>
    public int CompareSnapshotOrder(ulong leftId, ulong rightId)
    {
        if (!nodes.TryGetValue(leftId, out var left) || !IsSnapshotVisible(left)
            || !nodes.TryGetValue(rightId, out var right) || !IsSnapshotVisible(right))
            throw new InvalidOperationException("Cannot order an identity outside the native snapshot.");
        if (ReferenceEquals(left, right)) return 0;
        static List<Node> Path(Node node)
        {
            var path = new List<Node>();
            for (Node? cursor = node; cursor is not null; cursor = cursor.Parent) path.Add(cursor);
            path.Reverse();
            return path;
        }
        var a = Path(left); var b = Path(right);
        int i = 0;
        while (i < a.Count && i < b.Count && ReferenceEquals(a[i], b[i])) i++;
        if (i == a.Count) return -1;
        if (i == b.Count) return 1;
        var parent = a[i].Parent;
        if (parent is null || !ReferenceEquals(parent, b[i].Parent) || a[i].Link is null || b[i].Link is null)
            throw new InvalidOperationException("Visible journal paths do not share a valid parent.");
        return parent.Children.SnapshotRank(a[i].Link!).CompareTo(parent.Children.SnapshotRank(b[i].Link!));
    }

    /// <summary>Full snapshot oracle for differential checks and eventual
    /// fallback. Normal delta consumers should use retained state directly;
    /// this traversal is not the commissioned scalability solution.</summary>
    public List<LexborStreamingParser.SnapshotNode> Snapshot()
    {
        if (!nodes.TryGetValue(document.Id, out var root) || !ReferenceEquals(root, document))
            throw new InvalidOperationException("Journal document identity is no longer live.");
        var result = new List<LexborStreamingParser.SnapshotNode>();
        var stack = new Stack<(Node Node, ulong Parent, bool Fragment)>();
        stack.Push((document, 0, false));
        while (stack.Count != 0)
        {
            var (node, parent, fragment) = stack.Pop();
            if (node.Kind == 0 && !ReferenceEquals(node, document)) continue;
            if (node.Kind is not (0 or 1 or 2 or 3 or 4 or 5) && !(fragment && node.Kind == 11)) continue;
            result.Add(Record(node, parent));
            if (node.Kind == 2)
            {
                if (node.TemplateContent is not null) stack.Push((node.TemplateContent, node.Id, true));
            }
            else if (node.Kind is 0 or 1 or 11)
                foreach (var child in node.Children.Ordered(reverse: true))
                    stack.Push((child, node.Id, false));
        }
        return result;
    }
}

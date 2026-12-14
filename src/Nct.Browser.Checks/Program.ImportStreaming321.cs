using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

internal partial class Program
{
    // ---- 321. per-boundary script execution (Stage 4 Step 4) ----
    // Scripts execute at their parser frontier: they observe the
    // synchronised frontier DOM and styles, later input is absent,
    // and document.write runs through the production stream-stack.
    // Blocking scripts settle the frontier (scripted prefixes may
    // present); async/defer/module stay queued and fall back.
    static async Task Section321()
    {
        MirrorCheckpoint321();
        if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
        {
            NativeJournal321();
            await ScriptedPrefix321();
            await BoundaryOrder321();
            await DocumentWrite321();
            await ExternalDelayed321();
            await ExternalCancelled321();
            await AsyncDeferOrder321();
            await ScriptError321();
            await Lifecycle321();
            await FirstPaintTiming321();
            await AsyncFallback321();
        }
        else Console.WriteLine("skipped section 321 (needs production Lexbor plus JavaScriptCore)");
    }

    // Compare journal identities against the parser's own full snapshots.
    // This is a coverage pin, not a substitute for proving the complete
    // incremental mirror or its per-checkpoint ordering semantics.
    sealed class JournalNode321(int kind, int ns, byte[] name, byte[] text, List<(ulong Id, byte[] Name, byte[] Value)> attrs)
    {
        public int Kind = kind, Namespace = ns;
        public byte[] Name = name;
        public List<byte> Text = [.. text];
        public List<(ulong Id, byte[] Name, byte[] Value)> Attrs = attrs;
    }

    sealed class SyntheticSnapshot321(IReadOnlyList<SnapshotRecord> records) : IStreamingSnapshotView
    {
        readonly Dictionary<ulong, SnapshotRecord> byId = records.ToDictionary(r => r.Id);
        readonly Dictionary<ulong, List<ulong>> kids = records.GroupBy(r => r.Parent).ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList());
        readonly Dictionary<ulong, int> order = records.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);
        public bool TryGetRecord(ulong id, out SnapshotRecord record) => byId.TryGetValue(id, out record);
        public IReadOnlyList<ulong> SnapshotChildren(ulong id) => kids.TryGetValue(id, out var list) ? list : [];
        public bool TryGetReconciliationIndex(ulong id, out int index)
        {
            index = -1;
            if (!byId.TryGetValue(id, out var node) || !byId.TryGetValue(node.Parent, out var parent)) return false;
            var list = kids.GetValueOrDefault(parent.Id) ?? [];
            if (parent.Kind == 2)
            {
                var content = list.FirstOrDefault(c => byId[c].Kind == 11);
                if (content != 0 && kids.TryGetValue(content, out var contentKids)) list = contentKids;
            }
            index = list.Where(c => byId[c].Kind is not (5 or 11)).ToList().IndexOf(id);
            return index >= 0;
        }
        public int CompareSnapshotOrder(ulong leftId, ulong rightId) => order[leftId].CompareTo(order[rightId]);
    }

    static string JournalMirror321(BrowserDocument document)
    {
        var result = new StringBuilder();
        void Visit(BrowserDocument.Node node)
        {
            void Field(string? value) { value ??= ""; result.Append(value.Length).Append(':').Append(value); }
            Field(node.Id); Field(node.Kind.ToString()); Field(node.Name); Field(node.Namespace); Field(node.Text);
            var attrs = node.Attributes; result.Append('[').Append(attrs.Count).Append(']');
            foreach (var attr in attrs) { Field(attr.Key); Field(attr.Value); }
            var children = node.Children; result.Append('{').Append(children.Count).Append('}');
            foreach (var child in children) Visit(child);
            var fragment = document.TemplateContentOf(node);
            result.Append(fragment is null ? '0' : '1');
            if (fragment is not null) Visit(fragment);
        }
        Visit(document.DocumentNode);
        return result.ToString();
    }

    static void NativeJournal321()
    {
        static bool Covered(ulong id, Dictionary<ulong, LexborStreamingParser.SnapshotNode> tree, HashSet<ulong> changed)
        {
            var visited = new HashSet<ulong>();
            while (tree.TryGetValue(id, out var node) && visited.Add(id))
            {
                if (changed.Contains(id)) return true;
                id = node.Parent;
            }
            return false;
        }
        static bool SameNode(LexborStreamingParser.SnapshotNode a, LexborStreamingParser.SnapshotNode b) =>
            a.Parent == b.Parent && a.Kind == b.Kind && a.Name == b.Name && a.Text == b.Text && a.Ns == b.Ns && a.Attrs.SequenceEqual(b.Attrs);
        static List<SnapshotRecord> Records(IEnumerable<LexborStreamingParser.SnapshotNode> records) =>
            records.Select(n => new SnapshotRecord(n.Id, n.Parent, n.Kind, n.Name, n.Text, n.Ns, n.Attrs)).ToList();
        static bool AppendDeltaMatches(LexborJournalTree.Delta delta, List<LexborStreamingParser.SnapshotNode> before, List<LexborStreamingParser.SnapshotNode> after)
        {
            if (!delta.AppendOnly) return true;
            if (after.Count != before.Count + delta.Added.Count) return false;
            var text = delta.TextChanged.ToDictionary(n => n.Id);
            for (int i = 0; i < before.Count; i++)
            {
                var old = before[i]; var current = after[i];
                if (old.Id != current.Id || old.Parent != current.Parent || old.Kind != current.Kind || old.Name != current.Name
                    || old.Ns != current.Ns || !old.Attrs.SequenceEqual(current.Attrs)) return false;
                if (old.Text != current.Text && (!text.TryGetValue(old.Id, out var changed) || changed.Text != current.Text)) return false;
            }
            for (int i = 0; i < delta.Added.Count; i++)
                if (delta.Added[i].Id != after[before.Count + i].Id || !SameNode(delta.Added[i], after[before.Count + i])) return false;
            return true;
        }
        static bool ParentAppendMatches(LexborJournalTree.Delta delta, List<LexborStreamingParser.SnapshotNode> before, List<LexborStreamingParser.SnapshotNode> after)
        {
            if (!delta.ParentAppend) return true;
            if (after.Count != before.Count + delta.ParentAdded.Count) return false;
            var text = delta.ParentTextChanged.ToDictionary(n => n.Id);
            int oldIndex = 0, addedIndex = 0;
            foreach (var current in after)
            {
                if (oldIndex < before.Count && before[oldIndex].Id == current.Id)
                {
                    var old = before[oldIndex++];
                    if (old.Parent != current.Parent || old.Kind != current.Kind || old.Name != current.Name || old.Ns != current.Ns
                        || !old.Attrs.SequenceEqual(current.Attrs)
                        || (old.Text != current.Text && (!text.TryGetValue(old.Id, out var changed) || changed.Text != current.Text))) return false;
                }
                else
                {
                    if (addedIndex >= delta.ParentAdded.Count || delta.ParentAdded[addedIndex].Id != current.Id
                        || !SameNode(delta.ParentAdded[addedIndex], current)) return false;
                    addedIndex++;
                }
            }
            return oldIndex == before.Count && addedIndex == delta.ParentAdded.Count;
        }
        static bool Covers(List<LexborStreamingParser.SnapshotNode> before, List<LexborStreamingParser.SnapshotNode> after, List<LexborStreamingParser.StreamChange> changes)
        {
            var old = before.ToDictionary(n => n.Id);
            var current = after.ToDictionary(n => n.Id);
            var dirty = changes.SelectMany(c => new[] { c.Node, c.Parent }).ToHashSet();
            foreach (var id in old.Keys.Union(current.Keys))
            {
                if (!old.TryGetValue(id, out var a)) { if (!Covered(id, current, dirty)) return false; }
                else if (!current.TryGetValue(id, out var b)) { if (!Covered(id, old, dirty)) return false; }
                else if (!SameNode(a, b) && !dirty.Contains(id)) return false;
            }
            var oldChildren = before.GroupBy(n => n.Parent).ToDictionary(g => g.Key, g => g.Select(n => n.Id).ToArray());
            var newChildren = after.GroupBy(n => n.Parent).ToDictionary(g => g.Key, g => g.Select(n => n.Id).ToArray());
            foreach (var parent in oldChildren.Keys.Union(newChildren.Keys))
            {
                var x = oldChildren.GetValueOrDefault(parent) ?? [];
                var y = newChildren.GetValueOrDefault(parent) ?? [];
                if (x.SequenceEqual(y) || dirty.Contains(parent)) continue;
                if (!old.ContainsKey(parent) && Covered(parent, current, dirty)) continue;
                if (!current.ContainsKey(parent) && Covered(parent, old, dirty)) continue;
                return false;
            }
            return true;
        }
        var fixtures = new (string Label, string[] Chunks)[]
        {
            ("append deltas", ["<html><body>a", "b<div>x", "y</div><p>z"]),
            ("fostered and coalesced text", ["<table>one", "<tr>two<td>x", "</td></tr>three", "</table>"]),
            ("formatting repair", ["<p><b>one<i>two", "</b>three", "</i><div>four"]),
            ("template contents", ["<template><div>one", "<template>two", "</template>three</div>", "</template><p>end"])
        };
        foreach (var (label, chunks) in fixtures)
        {
            using var session = new LexborStreamingParser.Session();
            var before = session.Snapshot();
            var shadow = new LexborJournalTree(before);
            using var incremental = new StreamingImport();
            using var full = new StreamingImport();
            incremental.SyncCheckpoint(Records(before));
            full.Sync(Records(before));
            var live = before.Select(n => n.Id).ToHashSet();
            var parents = before.ToDictionary(n => n.Id, n => n.Parent);
            var children = before.GroupBy(n => n.Parent).ToDictionary(g => g.Key, g => g.Select(n => n.Id).ToList());
            var nodes = before.ToDictionary(n => n.Id, n => new JournalNode321(n.Kind, n.Ns, Encoding.UTF8.GetBytes(n.Name), Encoding.UTF8.GetBytes(n.Text),
                n.Attrs.Select(a => (0UL, Encoding.UTF8.GetBytes(a.Name), Encoding.UTF8.GetBytes(a.Value))).ToList()));
            static string Decode(IEnumerable<byte> bytes)
            {
                var data = bytes.TakeWhile(b => b != 0).ToArray();
                return Encoding.UTF8.GetString(data);
            }
            List<ulong> Children(ulong id)
            {
                if (!children.TryGetValue(id, out var list)) children[id] = list = [];
                return list;
            }
            void Unlink(ulong id)
            {
                if (parents.TryGetValue(id, out var oldParent)) Children(oldParent).Remove(id);
                parents[id] = 0;
            }
            bool Replay(List<LexborStreamingParser.StreamChange> changes, List<LexborStreamingParser.SnapshotNode> snapshot)
            {
                bool valid = true;
                foreach (var change in changes)
                {
                    var id = change.Node;
                    switch (change.Kind)
                    {
                        case LexborStreamingParser.StreamChangeKind.Create:
                            valid &= live.Add(id);
                            parents[id] = change.Parent;
                            nodes[id] = new JournalNode321(change.NodeKind, change.Namespace,
                                change.NodeKind == 11 ? Encoding.UTF8.GetBytes("#template-content") : change.Name, [], []);
                            if (change.Parent != 0) Children(change.Parent).Add(id); // template contents
                            break;
                        case LexborStreamingParser.StreamChangeKind.Destroy:
                            live.Remove(id);
                            Unlink(id);
                            nodes.Remove(id);
                            break;
                        case LexborStreamingParser.StreamChangeKind.Remove:
                            valid &= parents.GetValueOrDefault(id) == change.Parent;
                            Unlink(id);
                            break;
                        case LexborStreamingParser.StreamChangeKind.Insert:
                            if (nodes.TryGetValue(id, out var inserted) && inserted.Kind is 3 or 4)
                                inserted.Text = [.. change.Value];
                            Unlink(id);
                            parents[id] = change.Parent;
                            var siblings = Children(change.Parent);
                            if (change.Reference == 0) siblings.Add(id);
                            else
                            {
                                int index = siblings.IndexOf(change.Reference);
                                if (index < 0) { valid = false; siblings.Add(id); }
                                else siblings.Insert(index, id);
                            }
                            break;
                        case LexborStreamingParser.StreamChangeKind.Attributes:
                            if (nodes.TryGetValue(id, out var element))
                                element.Attrs.Add((change.Reference, change.Name, change.Value));
                            break;
                        case LexborStreamingParser.StreamChangeKind.AttributeRemove:
                            if (nodes.TryGetValue(id, out var owner))
                            {
                                int index = owner.Attrs.FindIndex(a => a.Id == change.Reference);
                                if (index < 0) valid = false;
                                else owner.Attrs.RemoveAt(index);
                            }
                            break;
                        case LexborStreamingParser.StreamChangeKind.Text:
                            if (nodes.TryGetValue(id, out var text)) text.Text.AddRange(change.Value);
                            break;
                    }
                }
                var visible = snapshot.Select(n => n.Id).ToHashSet();
                foreach (var node in snapshot)
                {
                    valid &= live.Contains(node.Id) && parents.GetValueOrDefault(node.Id) == node.Parent;
                    if (!nodes.TryGetValue(node.Id, out var replayed)) { valid = false; continue; }
                    valid &= replayed.Kind == node.Kind && replayed.Namespace == node.Ns
                        && Decode(replayed.Name) == node.Name && Decode(replayed.Text) == node.Text
                        && replayed.Attrs.Select(a => (Decode(a.Name), Decode(a.Value))).SequenceEqual(node.Attrs);
                }
                foreach (var group in snapshot.GroupBy(n => n.Parent))
                    valid &= Children(group.Key).Where(visible.Contains).SequenceEqual(group.Select(n => n.Id));
                return valid;
            }
            session.EnableJournal();
            bool covered = true, sawChanges = false, sawAppendDelta = false, sawTemplateDelta = false, sawTemplateApplied = false, incrementalEnabled = true;
            foreach (var chunk in chunks)
            {
                var bytes = Encoding.UTF8.GetBytes(chunk);
                session.Feed(bytes, 0, bytes.Length);
                var changes = session.DrainJournal();
                var after = session.Snapshot();
                var delta = shadow.Apply(changes);
                var replayed = shadow.Snapshot();
                bool applied = incrementalEnabled && (delta.AppendOnly
                    ? incremental.TrySyncJournalAppend(shadow.DocumentId, Records(delta.Added), Records(delta.TextChanged))
                    : delta.ParentAppend && incremental.TrySyncJournalParentAppend(shadow.DocumentId, shadow, Records(delta.ParentAdded), Records(delta.ParentTextChanged)));
                if (!applied) { incrementalEnabled = false; incremental.Sync(Records(after)); }
                full.Sync(Records(after));
                sawTemplateApplied |= applied && !delta.AppendOnly && delta.ParentAppend && delta.ParentAdded.Count != 0;
                covered &= incremental.Document.Version == full.Document.Version && incremental.Document.LayoutEpoch == full.Document.LayoutEpoch
                    && JournalMirror321(incremental.Document) == JournalMirror321(full.Document);
                var expectedChildren = after.GroupBy(n => n.Parent).ToDictionary(g => g.Key, g => g.Select(n => n.Id).ToArray());
                bool lookupsMatch = after.All(n => shadow.TryGetSnapshotRecord(n.Id, out var found) && found is not null && SameNode(found, n)
                    && shadow.SnapshotChildren(n.Id).SequenceEqual(expectedChildren.GetValueOrDefault(n.Id) ?? []));
                foreach (var group in after.GroupBy(n => n.Parent))
                {
                    var records = group.ToArray();
                    var siblings = records.Select(n => n.Id).ToArray();
                    int reconciliationIndex = 0;
                    for (int i = 0; i < siblings.Length; i++)
                    {
                        lookupsMatch &= shadow.TryGetSnapshotNeighbours(siblings[i], out var parent, out var previous, out var next)
                            && parent == group.Key && previous == (i == 0 ? 0UL : siblings[i - 1])
                            && next == (i + 1 == siblings.Length ? 0UL : siblings[i + 1])
                            && shadow.TryGetSnapshotIndex(siblings[i], out var index) && index == i;
                        if (records[i].Kind is 1 or 2 or 3 or 4)
                            lookupsMatch &= shadow.TryGetReconciliationIndex(siblings[i], out var target) && target == reconciliationIndex++;
                    }
                }
                for (int i = 0; i < after.Count; i++)
                {
                    lookupsMatch &= shadow.CompareSnapshotOrder(after[i].Id, after[i].Id) == 0;
                    if (i != 0)
                        lookupsMatch &= shadow.CompareSnapshotOrder(after[i - 1].Id, after[i].Id) < 0
                            && shadow.CompareSnapshotOrder(after[i].Id, after[i - 1].Id) > 0;
                }
                sawChanges |= changes.Count != 0;
                sawAppendDelta |= delta.AppendOnly && delta.Added.Count != 0;
                sawTemplateDelta |= delta.ParentAppend && !delta.AppendOnly && delta.ParentAdded.Count != 0;
                covered &= Covers(before, after, changes) && Replay(changes, after) && AppendDeltaMatches(delta, before, after)
                    && ParentAppendMatches(delta, before, after) && lookupsMatch
                    && replayed.Count == after.Count
                    && replayed.Zip(after).All(pair => pair.First.Id == pair.Second.Id && SameNode(pair.First, pair.Second));
                before = after;
            }
            session.DisableJournal();
            bool cannotReenable = false;
            try { session.EnableJournal(); } catch (InvalidOperationException) { cannotReenable = true; }
            session.Finish();
            var end = Records(session.Snapshot()); // Finish is intentionally reconciled by full snapshot.
            incremental.Sync(end); full.Sync(end);
            covered &= incremental.Document.Version == full.Document.Version && JournalMirror321(incremental.Document) == JournalMirror321(full.Document);
            Check(covered && sawChanges && cannotReenable && (label != "append deltas" || sawAppendDelta)
                && (label != "template contents" || (sawTemplateDelta && sawTemplateApplied)), "321: native change journal covers " + label);
        }
        using (var session = new LexborStreamingParser.Session())
        {
            var shadow = new LexborJournalTree(session.Snapshot());
            session.EnableJournal();
            var bytes = Encoding.UTF8.GetBytes("<p>A\U0001F30DB</p>");
            var pieces = new[] { bytes[..5], bytes[5..7], bytes[7..] };
            bool same = true;
            foreach (var piece in pieces)
            {
                session.Feed(piece, 0, piece.Length);
                _ = shadow.Apply(session.DrainJournal());
                var expected = session.Snapshot();
                var actual = shadow.Snapshot();
                same &= actual.Count == expected.Count && actual.Zip(expected).All(pair => pair.First.Id == pair.Second.Id && SameNode(pair.First, pair.Second));
            }
            session.DisableJournal();
            session.Finish();
            Check(same, "321: native journal retains UTF-8 text split across feeds");
        }
    }

    // Exercise the mirror independently of the native parser: these are
    // legal intermediate snapshots, not just final parser trees. A delta
    // reconciler must retain pending placements across checkpoints.
    static void MirrorCheckpoint321()
    {
        static SnapshotRecord R(ulong id, ulong parent, int kind, string name = "") =>
            new(id, parent, kind, name, "", 1, Array.Empty<(string, string)>());

        using var mirror = new StreamingImport();
        var root = R(1, 0, 0);
        var template = R(2, 1, 2, "template");
        var fragment = R(3, 2, 11);
        var transientChild = R(4, 2, 1, "span");
        var sibling = R(5, 1, 1, "div");
        var contentChild = R(6, 3, 1, "b");
        mirror.SyncCheckpoint(new[] { root, template, fragment, contentChild, transientChild, sibling });
        var templateNode = mirror.TryGetNode(2)!;
        var childNode = mirror.TryGetNode(4)!;
        var siblingNode = mirror.TryGetNode(5)!;
        var content = mirror.Document.TemplateContentOf(templateNode)!;
        Check(childNode.Parent is null && content.Children.Count == 1,
            "321: transient template child remains detached until content placement");
        Check(mirror.Document.DocumentNode.Children.Select(n => n.Id).SequenceEqual(new[] { templateNode.Id, siblingNode.Id }),
            "321: clamped ordinary placement converges when template is ordered");

        mirror.SyncCheckpoint(new[] { root, template, fragment, contentChild, R(4, 3, 1, "span"), sibling });
        Check(ReferenceEquals(childNode, mirror.TryGetNode(4)) && content.Children.Last().Id == childNode.Id,
            "321: later content placement retains the transient child's identity");

        using (mirror.Document.BankScriptMutations())
            mirror.Document.SetAttribute(siblingNode, "id", "script-owned");
        mirror.SyncCheckpoint(new[] { root, template, fragment, contentChild, R(4, 3, 1, "span"), sibling });
        Check(siblingNode.GetAttribute("id") == "script-owned",
            "321: later snapshot does not undo boundary script ownership");

        // Even an unchanged native snapshot can require work after a
        // script inserts a mirror-only node ahead of parser-owned nodes.
        var extra = mirror.Document.CreateElement("aside", "http://www.w3.org/1999/xhtml");
        using (mirror.Document.BankScriptMutations())
            mirror.Document.Insert(mirror.Document.DocumentNode, extra, 0);
        mirror.SyncCheckpoint(new[] { root, template, fragment, contentChild, R(4, 3, 1, "span"), sibling });
        Check(mirror.Document.DocumentNode.Children.Select(n => n.Id).SequenceEqual(new[] { templateNode.Id, extra.Id, siblingNode.Id })
            && mirror.PendingPositions.Contains(5),
            "321: first unchanged checkpoint preserves two-pass ordering decisions");
        mirror.SyncCheckpoint(new[] { root, template, fragment, contentChild, R(4, 3, 1, "span"), sibling });
        Check(mirror.Document.DocumentNode.Children.Select(n => n.Id).SequenceEqual(new[] { templateNode.Id, siblingNode.Id, extra.Id })
            && !mirror.PendingPositions.Contains(5),
            "321: later unchanged checkpoint continues ordering around a script insertion");

        using var delta = new StreamingImport();
        using var full = new StreamingImport();
        static string Tree(BrowserDocument.Node n) =>
            $"({n.Id}:{n.Kind}:{n.Name}:{n.Text}:{string.Join('|', n.Attributes.Select(a => a.Key + '=' + a.Value))}{string.Concat(n.Children.Select(Tree))})";
        bool Same() => delta.Document.Version == full.Document.Version && Tree(delta.Document.DocumentNode) == Tree(full.Document.DocumentNode);
        var body = R(10, 1, 1, "body");
        var text = R(11, 10, 3) with { Text = "a" };
        var start = new[] { root, body, text };
        delta.SyncCheckpoint(start); full.Sync(start);
        // A script may allocate a detached node without changing the
        // importing tree. It still advances Version and node identities.
        delta.Document.CreateElement("aside", "http://www.w3.org/1999/xhtml");
        full.Document.CreateElement("aside", "http://www.w3.org/1999/xhtml");
        var append = new[] { root, body, text with { Text = "ab" }, R(12, 10, 1, "div") };
        delta.SyncCheckpoint(append); full.Sync(append);
        Check(Same(), "321: append checkpoint matches full sync after detached allocation, including text and version");
        using (delta.Document.BankScriptMutations()) delta.Document.SetAttribute(delta.TryGetNode(10)!, "id", "owned");
        using (full.Document.BankScriptMutations()) full.Document.SetAttribute(full.TryGetNode(10)!, "id", "owned");
        var afterScript = new[] { root, body, text with { Text = "abc" }, R(12, 10, 1, "div"), R(13, 10, 1, "p") };
        delta.SyncCheckpoint(afterScript); full.Sync(afterScript);
        Check(Same(), "321: checkpoint falls back after boundary script mutation");

        using var movedDelta = new StreamingImport();
        using var movedFull = new StreamingImport();
        movedDelta.SyncCheckpoint(append); movedFull.Sync(append);
        var reordered = new[] { root, body, R(12, 10, 1, "div"), text with { Text = "ab" } };
        movedDelta.SyncCheckpoint(reordered); movedFull.Sync(reordered);
        Check(movedDelta.Document.Version == movedFull.Document.Version && Tree(movedDelta.Document.DocumentNode) == Tree(movedFull.Document.DocumentNode),
            "321: checkpoint falls back when parser reorders existing nodes");

        using var caseDelta = new StreamingImport();
        using var caseFull = new StreamingImport();
        var noncanonical = body with { Attrs = new[] { ("ID", "value") } };
        var caseSnapshot = new[] { root, noncanonical };
        caseDelta.SyncCheckpoint(caseSnapshot); caseFull.Sync(caseSnapshot);
        caseDelta.SyncCheckpoint(caseSnapshot); caseFull.Sync(caseSnapshot);
        Check(caseDelta.Document.Version == caseFull.Document.Version && Tree(caseDelta.Document.DocumentNode) == Tree(caseFull.Document.DocumentNode),
            "321: noncanonical attributes retain full sync version semantics");

        using var journal = new StreamingImport();
        using var journalFull = new StreamingImport();
        journal.SyncCheckpoint(new[] { root }); journalFull.Sync(new[] { root });
        bool accepted = journal.TrySyncJournalAppend(root.Id, new[] { body, text }, []);
        journalFull.Sync(start);
        accepted &= journal.TrySyncJournalAppend(root.Id, new[] { R(12, 10, 1, "div") }, new[] { text with { Text = "ab" } });
        journalFull.Sync(append);
        Check(accepted && journal.Document.Version == journalFull.Document.Version && Tree(journal.Document.DocumentNode) == Tree(journalFull.Document.DocumentNode),
            "321: journal append deltas preserve full sync tree and version");
        using (journal.Document.BankScriptMutations()) journal.Document.SetAttribute(journal.TryGetNode(10)!, "id", "owned");
        using (journalFull.Document.BankScriptMutations()) journalFull.Document.SetAttribute(journalFull.TryGetNode(10)!, "id", "owned");
        var beforeDecline = journal.Document.Version;
        bool declined = !journal.TrySyncJournalAppend(root.Id, new[] { R(13, 10, 1, "p") }, new[] { text with { Text = "abc" } });
        bool unchanged = journal.Document.Version == beforeDecline;
        journal.Sync(afterScript); journalFull.Sync(afterScript);
        Check(declined && unchanged && journal.Document.Version == journalFull.Document.Version && Tree(journal.Document.DocumentNode) == Tree(journalFull.Document.DocumentNode),
            "321: journal append declines connected script mutations before changing the mirror");

        using var parentDelta = new StreamingImport();
        using var parentFull = new StreamingImport();
        var left = R(30, 10, 1, "div"); var right = R(31, 10, 1, "div");
        var oldText = R(32, 31, 3) with { Text = "old" };
        var initial = new[] { root, body, left, right, oldText };
        parentDelta.SyncCheckpoint(new[] { root }); parentFull.Sync(new[] { root });
        bool parentAccepted = parentDelta.TrySyncJournalAppend(root.Id, initial.Skip(1).ToArray(), []);
        parentFull.Sync(initial);
        var span = R(33, 30, 1, "span"); var templ = R(34, 10, 2, "template");
        var frag = R(35, 34, 11); var inside = R(36, 35, 1, "b");
        var updatedText = oldText with { Text = "updated" };
        var parentSnapshot = new[] { root, body, left, span, right, updatedText, templ, frag, inside };
        parentAccepted &= parentDelta.TrySyncJournalParentAppend(root.Id, new SyntheticSnapshot321(parentSnapshot),
            new[] { span, templ, frag, inside }, new[] { updatedText });
        parentFull.Sync(parentSnapshot);
        Check(parentAccepted && parentDelta.Document.Version == parentFull.Document.Version && JournalMirror321(parentDelta.Document) == JournalMirror321(parentFull.Document),
            "321: per-parent journal appends preserve interleaved text and template placement");
        using (parentDelta.Document.BankScriptMutations()) parentDelta.Document.SetAttribute(parentDelta.TryGetNode(36)!, "id", "owned");
        using (parentFull.Document.BankScriptMutations()) parentFull.Document.SetAttribute(parentFull.TryGetNode(36)!, "id", "owned");
        var versionBeforeDecline = parentDelta.Document.Version;
        bool templateDeclined = !parentDelta.TrySyncJournalParentAppend(root.Id, new SyntheticSnapshot321(parentSnapshot), [], []);
        bool templateUnchanged = parentDelta.Document.Version == versionBeforeDecline;
        parentDelta.Sync(parentSnapshot); parentFull.Sync(parentSnapshot);
        Check(templateDeclined && templateUnchanged && parentDelta.Document.Version == parentFull.Document.Version && JournalMirror321(parentDelta.Document) == JournalMirror321(parentFull.Document),
            "321: journal declines script mutations in inert template content before changing the mirror");

        // Moving one earlier record can displace an otherwise unchanged,
        // initially aligned later sibling. A worklist must schedule the
        // affected sibling rather than only native records that changed.
        using var shifted = new StreamingImport();
        var a = R(20, 1, 1, "a"); var b = R(21, 1, 1, "b");
        var c = R(22, 1, 1, "c"); var d = R(23, 1, 1, "d");
        shifted.Sync(new[] { root, c, b, a, d });
        shifted.Sync(new[] { root, a, b, c, d });
        Check(shifted.Document.DocumentNode.Children.Select(n => n.Id).SequenceEqual(new[]
            { shifted.TryGetNode(20)!.Id, shifted.TryGetNode(21)!.Id, shifted.TryGetNode(22)!.Id, shifted.TryGetNode(23)!.Id }),
            "321: native reorder also reconciles an unchanged displaced sibling");
    }

    static async Task ScriptedPrefix321()
    {
        // A blocking script mutates and reads at its boundary: later
        // input is absent, the mutation sticks, the fenced read sees
        // the frontier layout, and the settled prefix presents.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<style>body{margin:0}</style><div id='a' style='height:30px'>a</div>"
            + "<script>window.__seen = document.querySelectorAll('div').length;"
            + "document.getElementById('a').textContent = 'A!';"
            + "window.__w = document.getElementById('a').offsetWidth;</script>" + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(Convert.ToDouble(view.Evaluate("window.__seen")) == 1,
            "321: boundary script observes only its frontier input");
        Check((string?)view.Evaluate("document.getElementById('a').textContent") == "A!",
            "321: boundary script mutation is in the final tree");
        Check(Convert.ToDouble(view.Evaluate("window.__w")) == 400,
            "321: boundary geometry read fences to the frontier layout");
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: executed blocking script presents one prefix");
        Check(view.LastStreamingInvalidatedForChecks, "321: boundary execution still invalidates as later bytes arrive");
        using var reference = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        reference.SetViewport(400, 768);
        await LoadOneShotAsync(reference, bytes);
        Check(Pixels320(view, 400, 768).SequenceEqual(Pixels320(reference, 400, 768)),
            "321: scripted final pixels equal the one-shot reference");
    }

    static async Task BoundaryOrder321()
    {
        // Interleaved scripts run in document order, each seeing only
        // the content before it (plus earlier scripts' effects).
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<div id='d1'></div>"
            + "<script>window.__o = '1:' + document.querySelectorAll('div').length + ';';</script>"
            + "<div id='d2'></div>"
            + "<script>window.__o += '2:' + document.querySelectorAll('div').length + ';';</script>"
            + "<div id='d3'></div>"
            + "<script>window.__o += '3:' + document.querySelectorAll('div').length + ';';</script>"
            + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check((string?)view.Evaluate("window.__o") == "1:1;2:2;3:3;",
            "321: boundaries execute in document order over their frontiers");
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: ordered boundaries settle one prefix");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: ordered boundaries publish the final page");
    }

    static async Task DocumentWrite321()
    {
        // document.write inserts at the frontier synchronously: the
        // written markup (with its own nested script and write)
        // parses and runs before the writing call returns.
        var html = "<div id='before'>0</div>"
            + "<script>document.write(\"<div id='w1'>one</div><script>window.__nested = 1;<\\/script>\");"
            + "document.write(\"<div id='w2'>two</div>\");"
            + "window.__afterWrite = document.getElementById('w2') !== null;</script>"
            + "<div id='after'>1</div>";
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(Convert.ToBoolean(view.Evaluate("window.__afterWrite")),
            "321: written markup is present before the writing call returns");
        Check(Convert.ToDouble(view.Evaluate("window.__nested")) == 1,
            "321: nested written script executes");
        Check((string?)view.Evaluate("document.getElementById('w1').textContent") == "one",
            "321: first written node lands in the tree");
        Check((string?)view.Evaluate("document.getElementById('w2').textContent") == "two",
            "321: second write lands in the tree");
        Check(Convert.ToDouble(view.Evaluate("document.querySelectorAll('div').length")) == 4,
            "321: written nodes join the frontier document exactly once");
    }

    sealed class DelayedScriptFetcher : PageFetcher
    {
        public readonly TaskCompletionSource Requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly string pageHtml;
        readonly string scriptJs;
        public DelayedScriptFetcher(string pageHtml, string scriptJs) { this.pageHtml = pageHtml; this.scriptJs = scriptJs; }
        public override async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (uri.AbsolutePath.EndsWith(".js", StringComparison.Ordinal))
            {
                Requested.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(scriptJs));
            }
            return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(pageHtml));
        }
        // The script fetch arrives on the script transport, not
        // FetchAsync: route it (and the checked page fetch) to the
        // same gated web, or the gated request never fires.
        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
        public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }

    static async Task ExternalDelayed321()
    {
        // A delayed blocking external stalls the frontier (no later
        // input executes first) and settles it once arrived.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<style>body{margin:0}</style><div>top</div>"
            + "<script src='https://x.test/slow.js'></script>"
            + "<script>window.__log.push('inline');</script>" + filler;
        var fetcher = new DelayedScriptFetcher(pageHtml,
            "window.__log = window.__log || []; window.__log.push('slow');");
        // The inline script assumes the array exists, so an
        // unblocked inline running first would throw instead of
        // recording: only parser order yields "slow,inline".
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        var navigation = view.NavigateAsync(new Uri("https://x.test/page"));
        await fetcher.Requested.Task.WaitAsync(TimeSpan.FromSeconds(30));
        fetcher.Release.TrySetResult();
        await navigation;
        Check((string?)view.Evaluate("window.__log.join(',')") == "slow,inline",
            "321: delayed blocking external preserves parser order");
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: settled external still presents one prefix");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: delayed external publishes its final page");
        Check(Convert.ToDouble(view.Evaluate("document.querySelectorAll('div').length")) > 3000,
            "321: delayed external keeps the full final tree");
    }

    static async Task ExternalCancelled321()
    {
        // Cancelling mid-fetch aborts the generation: nothing
        // publishes, the session and mirror are disposed, and no
        // lifecycle fires on the dead context.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<div>top</div><script src='https://x.test/never.js'></script>" + filler;
        var fetcher = new DelayedScriptFetcher(pageHtml, "window.__never = 1;");
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        var beforeSessions = LexborStreamingParser.LiveSessions();
        var beforeDocuments = LexborStreamingParser.LiveDocuments();
        using var cancel = new CancellationTokenSource();
        var navigation = view.NavigateAsync(new Uri("https://x.test/page"), cancel.Token);
        await fetcher.Requested.Task.WaitAsync(TimeSpan.FromSeconds(30));
        cancel.Cancel();
        bool threw = false;
        try { await navigation; }
        catch (OperationCanceledException) { threw = true; }
        Check(threw, "321: cancelled import aborts the navigation");
        Check(LexborStreamingParser.LiveSessions() == beforeSessions && LexborStreamingParser.LiveDocuments() == beforeDocuments,
            "321: cancelled import disposes its session and mirror");
        Check(!view.HasProvisionalLayout && view.Layout is null, "321: cancelled import publishes nothing");
    }

    sealed class CheckedPageFetcher : PageFetcher
    {
        readonly string pageHtml;
        readonly Dictionary<string, string> scripts;
        public CheckedPageFetcher(string pageHtml, Dictionary<string, string> scripts) { this.pageHtml = pageHtml; this.scripts = scripts; }
        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            if (scripts.TryGetValue(uri.AbsolutePath, out var js))
                return Task.FromResult(new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes(js)));
            return Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(pageHtml)));
        }
        // Script and checked transports ride the same canned web:
        // without this, script fetches fall through to the real
        // HTTP loop and the fixture hangs (ExternalDelayed321's
        // 30-second wait caught exactly that).
        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
        public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }

    static async Task AsyncDeferOrder321()
    {
        // Async runs when ready (here: at the next checkpoint, still
        // loading); defer and modules wait for EOF and run in order
        // before DOMContentLoaded.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<script>window.__log = ['b1:' + document.readyState];</script>"
            + "<script async src='https://x.test/a.js'></script>"
            + "<script defer src='https://x.test/d.js'></script>"
            + "<script>window.__log.push('b2:' + document.readyState);"
            + "document.addEventListener('DOMContentLoaded', () => window.__log.push('dcl:' + document.readyState));</script>"
            + filler;
        var fetcher = new CheckedPageFetcher(pageHtml, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/a.js"] = "window.__log.push('a1:' + document.readyState);",
            ["/d.js"] = "window.__log.push('d1:' + document.readyState);",
        });
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        await view.NavigateAsync(new Uri("https://x.test/page"));
        Check((string?)view.Evaluate("window.__log.join(',')") == "b1:loading,a1:loading,b2:loading,d1:interactive,dcl:interactive",
            "321: async/defer run in contract order around the blocking pass");
        Check(view.Evaluate("document.readyState") as string == "complete",
            "321: deferred pass completes the lifecycle");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: async/defer ordering publishes its final page");
    }

    static async Task ScriptError321()
    {
        // A throwing script records a diagnostic and the pipeline
        // continues: later scripts run, the page publishes, and the
        // lifecycle still fires.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<script>document.addEventListener('DOMContentLoaded', () => window.__dcl = 1);</script>"
            + "<script>throw new Error('kablam');</script>"
            + "<script>window.__afterError = 1;</script>" + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.ScriptDiagnostics.Any(d => d.Contains("kablam")),
            "321: throwing boundary script records its diagnostic");
        Check(Convert.ToDouble(view.Evaluate("window.__afterError")) == 1,
            "321: pipeline continues after a throwing script");
        Check(Convert.ToDouble(view.Evaluate("window.__dcl")) == 1,
            "321: lifecycle still fires after a throwing script");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: throwing script still publishes its final page");
    }

    static async Task Lifecycle321()
    {
        // The lifecycle fires once, in order, after the deferred
        // phase: interactive before DOMContentLoaded, complete
        // before window load. The boundary script observes loading.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<script>window.__lc = [document.readyState];"
            + "document.addEventListener('DOMContentLoaded', () => window.__lc.push('dcl:' + document.readyState));"
            + "window.addEventListener('load', () => window.__lc.push('load:' + document.readyState));</script>"
            + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check((string?)view.Evaluate("window.__lc.join(',')") == "loading,dcl:interactive,load:complete",
            "321: lifecycle fires once in contract order");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: lifecycle ordering publishes its final page");
    }

    static async Task FirstPaintTiming321()
    {
        // Timestamps: the settled prefix paints before EOF, and the
        // import end follows it.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var html = "<style>body{margin:0}</style><script>globalThis.step4ran = 1;</script>" + filler;
        var bytes = Encoding.UTF8.GetBytes(html);
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        view.SetViewport(400, 768);
        await view.LoadBytesAsync(bytes);
        Check(view.LastStreamingPresentationsForChecks.Count == 1, "321: timed import presents one prefix");
        Check(view.LastStreamingFirstPresentationMsForChecks >= 0
            && view.LastStreamingFirstPresentationMsForChecks <= view.LastStreamingImportEndMsForChecks,
            "321: first presentation precedes import end");
        Check(Convert.ToDouble(view.Evaluate("globalThis.step4ran")) == 1,
            "321: timed import executes its boundary script");
    }

    static async Task AsyncFallback321()
    {
        // Queued async never settles the frontier: full-import
        // fallback (no prefix), exactly like an unsettled sheet.
        // The async script still runs and the page publishes.
        var filler = string.Concat(Enumerable.Range(0, 3000).Select(i => $"<div style='height:30px'>f {i}</div>"));
        var pageHtml = "<style>body{margin:0}</style><div>top</div>"
            + "<script async src='https://x.test/a.js'></script>" + filler;
        var fetcher = new CheckedPageFetcher(pageHtml, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/a.js"] = "window.__asyncRan = 1;",
        });
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: networkGrant);
        view.SetViewport(400, 768);
        await view.NavigateAsync(new Uri("https://x.test/page"));
        Check(view.LastStreamingPresentationsForChecks.Count == 0, "321: queued async falls back to no prefix");
        Check(Convert.ToDouble(view.Evaluate("window.__asyncRan")) == 1,
            "321: queued async still executes");
        Check(!view.HasProvisionalLayout && view.Layout is not null, "321: queued async publishes its final page");
    }
}

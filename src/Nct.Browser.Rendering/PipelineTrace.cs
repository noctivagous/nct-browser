using System.Diagnostics;
using System.Text;

namespace Nct.Browser.Rendering;

public enum TraceState { Running, Completed, Failed, Cancelled, Skipped }
public sealed record TraceEntry(int Id, int? ParentId, string Name, TraceState State, long StartMs, long DurationMs, string? Detail);
public sealed record TraceSnapshot(int Generation, IReadOnlyList<TraceEntry> Entries, int Dropped)
{
    public string ToText()
    {
        var text = new StringBuilder();
        var children = Entries.GroupBy(e => e.ParentId ?? 0).ToDictionary(g => g.Key, g => g.ToArray());
        void Write(int parent, int depth)
        {
            if (!children.TryGetValue(parent, out var nodes)) return;
            foreach (var node in nodes)
            {
                text.Append(' ', depth * 2).Append(node.Name).Append(" [").Append(node.State).Append("] +").Append(node.StartMs).Append("ms, ").Append(node.DurationMs).Append("ms");
                if (node.Detail is not null) text.Append(" — ").Append(node.Detail);
                text.AppendLine();
                Write(node.Id, depth + 1);
            }
        }
        Write(0, 0);
        if (Dropped > 0) text.AppendLine($"{Dropped} operations omitted (trace limit).");
        return text.ToString();
    }
}

/// <summary>Bounded, thread-safe per-navigation operation trace. Times are monotonic.</summary>
public sealed class PipelineTrace
{
    private sealed class Node(int id, int? parent, string name, long start)
    {
        public int Id = id; public int? Parent = parent; public string Name = name; public long Start = start;
        public long? End; public TraceState State = TraceState.Running; public string? Detail;
    }
    private readonly object gate = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<Node> nodes = [];
    private const int Limit = 500;
    private int dropped;
    public int Generation { get; }
    public PipelineTrace(int generation) => Generation = generation;
    public int Start(string name, int? parent = null)
    {
        lock (gate)
        {
            if (nodes.Count >= Limit || parent == -1) { dropped++; return -1; }
            var id = nodes.Count + 1;
            nodes.Add(new Node(id, parent, name, clock.ElapsedMilliseconds));
            return id;
        }
    }
    public void End(int id, TraceState state = TraceState.Completed, string? detail = null)
    {
        lock (gate)
        {
            if (id <= 0 || id > nodes.Count) return;
            var node = nodes[id - 1];
            if (node.End is not null) return;
            node.State = state; node.Detail = detail; node.End = clock.ElapsedMilliseconds;
        }
    }
    public void CancelRunning()
    {
        lock (gate) foreach (var n in nodes.Where(n => n.End is null)) { n.State = TraceState.Cancelled; n.End = clock.ElapsedMilliseconds; }
    }
    public void FailRunningChildren(int parent, string detail)
    {
        lock (gate) foreach (var n in nodes.Where(n => n.Parent == parent && n.End is null)) { n.State = TraceState.Failed; n.Detail = detail; n.End = clock.ElapsedMilliseconds; }
    }
    public TraceSnapshot Snapshot()
    {
        lock (gate)
        {
            var now = clock.ElapsedMilliseconds;
            return new(Generation, nodes.Select(n => new TraceEntry(n.Id, n.Parent, n.Name, n.State, n.Start, (n.End ?? now) - n.Start, n.Detail)).ToArray(), dropped);
        }
    }
}

using Nct.Browser.Core.Scheduling;

namespace Nct.Browser.Rendering;

/// <summary>
/// Forwards work-scheduler transitions into a page context's
/// pipeline trace, so the Activity drawer shows queued, running,
/// completed, failed and cancelled work next to the fetch and
/// decode spans it already draws. A work item is one span: opened
/// at Queued, renamed by its run at Started, and ended by its
/// settle (a rejection is an instantly-failed span). The trace
/// bounds itself (500 nodes, drops counted), which is the
/// retention bound for scheduler diagnostics too.
/// </summary>
public sealed class PipelineTraceWorkSink(PageContext context) : IWorkTraceSink
{
    private readonly Dictionary<long, int> spans = new();

    public void OnWorkEvent(WorkTraceEvent e)
    {
        lock (spans)
        {
            switch (e.Kind)
            {
                case WorkTraceKind.Queued:
                    spans[e.ItemId] = context.Trace.Start($"Work queued: {e.Name}", context.TraceRoot);
                    break;
                case WorkTraceKind.Started:
                    if (spans.TryGetValue(e.ItemId, out var queuedSpan))
                        context.Trace.End(queuedSpan);
                    spans[e.ItemId] = context.Trace.Start($"Work: {e.Name}", context.TraceRoot);
                    break;
                case WorkTraceKind.Completed:
                    EndSpan(e, TraceState.Completed, e.Detail);
                    break;
                case WorkTraceKind.Failed:
                    EndSpan(e, TraceState.Failed, e.Detail);
                    break;
                case WorkTraceKind.Cancelled:
                    EndSpan(e, TraceState.Cancelled, e.Detail);
                    break;
                case WorkTraceKind.Rejected:
                    var span = context.Trace.Start($"Work rejected: {e.Name}", context.TraceRoot);
                    context.Trace.End(span, TraceState.Skipped, e.Detail);
                    break;
            }
        }
    }

    private void EndSpan(WorkTraceEvent e, TraceState state, string? detail)
    {
        if (spans.Remove(e.ItemId, out var span))
            context.Trace.End(span, state, detail);
        else
        {
            // Settled without a queued span (an item cancelled
            // before it ever queued): record it as an instant
            // entry so the drawer still shows the outcome.
            var instant = context.Trace.Start($"Work: {e.Name}", context.TraceRoot);
            context.Trace.End(instant, state, detail);
        }
    }
}

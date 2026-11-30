namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// The script-engine seam. JavaScriptCore is the chosen engine; keeping every
/// script call behind this interface means the binding can land (or a managed
/// fallback can stand in) without touching the document or session code.
///
/// The scheduling members are the engine's event-loop contract — a
/// documented subset of the HTML event loop, sized to what exists today:
/// one task queue per engine (which is to say, per page context), timers
/// registered by the DOM bindings against that queue, a microtask
/// checkpoint after every task, and total cancellation at disposal. There
/// is deliberately no rendering-opportunity or animation-frame source yet,
/// and no other task sources (network, user interaction) post here yet —
/// clicks are dispatched synchronously by the host. When those arrive they
/// join this queue rather than inventing their own.
/// </summary>
public interface IJsEngine : IDisposable
{
    /// <summary>Evaluates a script as a task: it runs to completion, then a
    /// microtask checkpoint drains before the call returns.</summary>
    object? Evaluate(string script);

    /// <summary>Enqueues a task to run on this engine's queue. Tasks run in
    /// enqueue order (due timers are promoted into the queue in due-time
    /// order when the queue is pumped). Throws after disposal.</summary>
    void QueueTask(Action task);

    /// <summary>
    /// Pumps the queue: promotes timers whose time has come, then runs at
    /// most <paramref name="maxTasks"/> tasks, performing a microtask
    /// checkpoint after each one. Returns how many tasks ran. A task that
    /// throws does not stop the pump; its error is collected (see the
    /// implementation's task-error surface). Safe to call after disposal —
    /// returns 0, because teardown paths pump while unwinding and must not
    /// have to check first. Nothing queued survives disposal: pending tasks
    /// and timers are dropped, never run.
    /// </summary>
    int RunTasks(int maxTasks = 32);

    /// <summary>
    /// Performs a microtask checkpoint now. For JavaScriptCore this is
    /// structural: its promise jobs drain whenever the JS stack empties —
    /// after every evaluation, native callback and task — which the
    /// engine's callers rely on and the checks verify. The seam exists so
    /// an engine without that behavior implements the checkpoint here.
    /// </summary>
    void RunMicrotaskCheckpoint();

    /// <summary>Queued tasks plus live timers (diagnostics and tests).</summary>
    int PendingWorkCount { get; }
}

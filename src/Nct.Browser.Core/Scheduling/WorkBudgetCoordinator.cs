namespace Nct.Browser.Core.Scheduling;

/// <summary>
/// The process-wide half of the work budget. Per-page limits
/// live in each <see cref="BrowserWorkScheduler"/> (page keys
/// are per-view objects), but the TOTAL concurrency limits are
/// properties of the process — network and CPU are shared by
/// every view — so the running totals live here, in one
/// coordinator shared by all schedulers. Before this split, each
/// view's scheduler enforced its own "total", so N views could
/// each consume the full limit; the two-page checks of that era
/// exercised two contexts in ONE view and could not see it.
///
/// Schedulers acquire a slot at dispatch and release it at
/// settle. A release raises <see cref="Released"/> (never under
/// this coordinator's lock), and every scheduler re-pumps in
/// response — including the releasing one. When schedulers with
/// different budgets share a coordinator, an item dispatches
/// only while the global count is under ITS scheduler's
/// configured total; with the uniform production budgets the
/// process-wide total is exactly the budget's total.
/// </summary>
public sealed class WorkBudgetCoordinator
{
    /// <summary>The coordinator every production scheduler uses
    /// unless one is injected (tests inject their own for
    /// isolation).</summary>
    public static WorkBudgetCoordinator Shared { get; } = new();

    private readonly object gate = new();
    private int runningIo, runningCpu;

    /// <summary>Raised after a slot is released, outside the
    /// coordinator's lock. Subscribers re-evaluate dispatch.</summary>
    public event Action? Released;

    internal bool TryAcquire(WorkExecution execution, WorkBudget budget)
    {
        lock (gate)
        {
            switch (execution)
            {
                case WorkExecution.AsyncIo:
                    if (runningIo >= budget.MaxConcurrentIoTotal) return false;
                    runningIo++;
                    return true;
                case WorkExecution.IsolatedCpu:
                    if (runningCpu >= budget.MaxConcurrentCpuTotal) return false;
                    runningCpu++;
                    return true;
                default:
                    // Page-owner work is serialized by the owner;
                    // it holds no coordinator slot.
                    return true;
            }
        }
    }

    internal void Release(WorkExecution execution)
    {
        lock (gate)
        {
            switch (execution)
            {
                case WorkExecution.AsyncIo: if (runningIo > 0) runningIo--; break;
                case WorkExecution.IsolatedCpu: if (runningCpu > 0) runningCpu--; break;
            }
        }
        Released?.Invoke();
    }

    /// <summary>Current global running counts, for diagnostics
    /// and tests.</summary>
    public (int Io, int Cpu) Snapshot()
    {
        lock (gate) return (runningIo, runningCpu);
    }
}

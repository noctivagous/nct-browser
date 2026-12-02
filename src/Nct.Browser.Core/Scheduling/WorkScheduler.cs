namespace Nct.Browser.Core.Scheduling;

/// <summary>How soon eligible work should run. Orders dispatch
/// only — urgency never skips required work and never preempts
/// running work. See docs/page-work-contracts.md.</summary>
public enum WorkUrgency { Background = 0, Normal = 1, Urgent = 2 }

/// <summary>Where a work item may run: asynchronous I/O and
/// isolated CPU work go to executors; page-owner work is
/// dispatched through the owning page's dispatcher so it stays
/// serialized with the owner.</summary>
public enum WorkExecution { AsyncIo, IsolatedCpu, PageOwner }

/// <summary>A work item's lifecycle. Transitions are the
/// scheduler's to make; a settled state never changes.</summary>
public enum WorkState { Queued, Running, Completed, Failed, Cancelled }

/// <summary>Budget limits for the scheduler (see the contracts
/// doc for the basis of the defaults). Queue bounds reject
/// rather than block when exceeded.</summary>
public sealed record WorkBudget(
    int MaxConcurrentIoPerPage = 4,
    int MaxConcurrentIoTotal = 8,
    int MaxConcurrentCpuPerPage = 2,
    int MaxConcurrentCpuTotal = 4,
    int MaxQueuedPerPage = 64,
    int MaxQueuedTotal = 256);

/// <summary>One unit of work for the scheduler. The page tag is
/// an opaque key (the owning context by reference) used only for
/// per-page accounting; the generation is carried for tracing.
/// Browser semantics never enter here — validity is the owner's
/// decision when a result returns.</summary>
public sealed class WorkRequest
{
    public required string Name { get; init; }
    public required object PageKey { get; init; }
    public int Generation { get; init; }
    public WorkUrgency Urgency { get; init; } = WorkUrgency.Normal;
    public WorkExecution Execution { get; init; } = WorkExecution.AsyncIo;
    public required Func<CancellationToken, Task> Run { get; init; }
    public IReadOnlyList<WorkHandle>? DependsOn { get; init; }
    public CancellationToken Cancellation { get; init; }
}

/// <summary>The result-returning variant of a work request.</summary>
public sealed class WorkRequest<T>
{
    public required string Name { get; init; }
    public required object PageKey { get; init; }
    public int Generation { get; init; }
    public WorkUrgency Urgency { get; init; } = WorkUrgency.Normal;
    public WorkExecution Execution { get; init; } = WorkExecution.AsyncIo;
    public required Func<CancellationToken, Task<T>> Run { get; init; }
    public IReadOnlyList<WorkHandle>? DependsOn { get; init; }
    public CancellationToken Cancellation { get; init; }
    /// <summary>Ownership path for a result the delegate produced
    /// but the scheduler will not deliver because the item settled
    /// Cancelled (a cancellation that landed after the delegate's
    /// last token check, before the result was accepted). Called
    /// exactly once with the produced value; never called for a
    /// delivered result, a failure, or work that never ran.
    /// Producers of results holding native resources (a decoded
    /// image) must set this — without it a discarded result has
    /// no owner and leaks.</summary>
    public Action<T>? DiscardResult { get; init; }
}

/// <summary>A live view of one enqueued item: its identity,
/// state, and a completion task that settles with the item
/// (successfully for Completed, cancelled for Cancelled, faulted
/// with the item's exception for Failed).</summary>
public class WorkHandle
{
    internal WorkHandle(long id, string name, int generation) { Id = id; Name = name; Generation = generation; }
    public long Id { get; }
    public string Name { get; }
    public int Generation { get; }
    public WorkState State { get; internal set; } = WorkState.Queued;
    /// <summary>The failure, when State is Failed.</summary>
    public Exception? Error { get; internal set; }
    /// <summary>Why the item was cancelled, when State is
    /// Cancelled: "caller", "dependency", "queue full" or
    /// "shutdown".</summary>
    public string? CancelReason { get; internal set; }
    public Task Completion { get; internal set; } = Task.CompletedTask;
    internal Action? CancelAction;
    /// <summary>Requests cancellation: queued work never runs;
    /// running work is signalled cooperatively (see the contracts
    /// doc — an in-flight operation is not forcibly stopped);
    /// settled work ignores it.</summary>
    public void Cancel() => CancelAction?.Invoke();
}

/// <summary>A handle whose completion carries the work's result.
/// The result of a cancelled item is never delivered: Result
/// cancels instead.</summary>
public sealed class WorkHandle<T> : WorkHandle
{
    internal WorkHandle(long id, string name, int generation) : base(id, name, generation) { }
    public Task<T> Result { get; internal set; } = Task.FromCanceled<T>(new CancellationToken(true));
}

/// <summary>Where executor work begins. Implementations must not
/// run the action inline on the scheduler's lock.</summary>
public interface IWorkExecutor
{
    void Start(Action run);
}

/// <summary>The default executor: the thread pool. One queued
/// pool item per work item — no dedicated thread per request.</summary>
public sealed class ThreadPoolWorkExecutor : IWorkExecutor
{
    public void Start(Action run) => ThreadPool.QueueUserWorkItem(static a => ((Action)a!)(), run);
}

/// <summary>Runs work inline on the dispatching thread. For
/// page-owner dispatch fallbacks and simple hosts.</summary>
public sealed class InlineWorkExecutor : IWorkExecutor
{
    public void Start(Action run) => run();
}

/// <summary>A controllable executor for deterministic tests:
/// started work queues here and runs only when the test pumps it,
/// on the test's thread. No timing sleeps are needed anywhere.</summary>
public sealed class ManualWorkExecutor : IWorkExecutor
{
    private readonly Queue<Action> pending = new();
    public int PendingCount { get { lock (pending) return pending.Count; } }
    public void Start(Action run) { lock (pending) pending.Enqueue(run); }
    /// <summary>Runs the oldest queued start, if any. Returns
    /// whether one ran.</summary>
    public bool RunNext()
    {
        Action? run;
        lock (pending) run = pending.Count > 0 ? pending.Dequeue() : null;
        if (run is null) return false;
        run();
        return true;
    }
    public void RunAll() { while (RunNext()) { } }
}

public enum WorkTraceKind { Queued, Started, Completed, Failed, Cancelled, Rejected }

/// <summary>One scheduler transition, for the Activity trace.
/// Carries identity and timing only — no page text.</summary>
public readonly record struct WorkTraceEvent(long ItemId, string Name, int Generation, WorkTraceKind Kind, string? Detail);

/// <summary>Receives scheduler transitions. Retention bounds are
/// the sink's business (the pipeline trace caps itself).</summary>
public interface IWorkTraceSink
{
    void OnWorkEvent(WorkTraceEvent e);
}

/// <summary>Point-in-time scheduler state for diagnostics: queue
/// depth, running counts by class, cumulative settled counts.</summary>
public readonly record struct WorkSchedulerSnapshot(
    int Queued, int RunningIo, int RunningCpu, int RunningOwner,
    long Completed, long Failed, long Cancelled);

/// <summary>
/// The bounded browser-local work scheduler defined by
/// docs/page-work-contracts.md. Queues eligible work under
/// per-page and shared budgets, orders by urgency with aging,
/// propagates cancellation and dependency failure, and settles
/// without polling (every state change re-evaluates dispatch).
/// It holds no browser semantics: page keys are opaque, results
/// return to callers untouched, and validity is the page owner's
/// decision.
/// </summary>
public sealed class BrowserWorkScheduler : IDisposable
{
    private sealed class Item
    {
        public required WorkHandle Handle;
        public required object PageKey;
        public required WorkExecution Execution;
        public required WorkUrgency Urgency;
        public required long Sequence;
        public required DateTimeOffset EnqueuedAt;
        public required Func<CancellationToken, Task<object?>> Run;
        public required IReadOnlyList<WorkHandle> DependsOn;
        public required CancellationTokenSource Cts;
        public required Action<object?> CompleteWith;
        public required Action<Exception> FailWith;
        public required Action CancelCompletion;
        public Action<object?>? Discard;
        public CancellationTokenRegistration CallerRegistration;
        public bool Settled;
    }

    private readonly object gate = new();
    private readonly WorkBudget budget;
    private readonly WorkBudgetCoordinator coordinator;
    private readonly IWorkExecutor ioExecutor;
    private readonly IWorkExecutor cpuExecutor;
    private readonly Action<Action>? ownerDispatch;
    private readonly IWorkTraceSink? trace;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource shutdown = new();
    private readonly List<Item> queue = [];
    // Handle completions are deferred and flushed after the
    // settle path's Pump, so a caller awaiting a handle observes
    // every dispatch that settle caused. All completion sources
    // are created with RunContinuationsAsynchronously, so
    // flushing under the gate cannot run caller code inline.
    private readonly List<Action> pendingCompletions = [];
    private long nextId;
    private long nextSequence;
    private bool disposed;
    private TaskCompletionSource? settledTcs;
    private int runningIo, runningCpu, runningOwner;
    private readonly Dictionary<object, (int Io, int Cpu)> runningByPage = new(ReferenceEqualityComparer.Instance);
    private long settledCompleted, settledFailed, settledCancelled;
    // Registrations and linked sources of settled items, disposed
    // ONLY by DrainDisposals, which never runs under the gate:
    // CancellationTokenRegistration.Dispose waits for an in-flight
    // callback, and the callback (CancelItem) waits for the gate —
    // disposing a registration while holding the gate deadlocks
    // against a cancellation executing on another thread (the
    // concrete case: a dependency cascade settling an item whose
    // caller token is being cancelled concurrently).
    private readonly List<CancellationTokenRegistration> deferredRegistrations = [];
    private readonly List<CancellationTokenSource> deferredSources = [];
    private bool disposalDrainPosted;
    /// <summary>Test seam (Checks only): invoked inside the
    /// enqueue lock immediately before the caller-token
    /// registration, so a test can land a cancellation in the
    /// historical check-then-register window deterministically.</summary>
    internal Action? BeforeRegisterHook;

    public BrowserWorkScheduler(
        WorkBudget? budget = null,
        IWorkExecutor? ioExecutor = null,
        IWorkExecutor? cpuExecutor = null,
        Action<Action>? ownerDispatch = null,
        IWorkTraceSink? trace = null,
        TimeProvider? clock = null,
        WorkBudgetCoordinator? coordinator = null)
    {
        this.budget = budget ?? new WorkBudget();
        this.coordinator = coordinator ?? WorkBudgetCoordinator.Shared;
        this.ioExecutor = ioExecutor ?? new ThreadPoolWorkExecutor();
        this.cpuExecutor = cpuExecutor ?? new ThreadPoolWorkExecutor();
        this.ownerDispatch = ownerDispatch;
        this.trace = trace;
        this.clock = clock ?? TimeProvider.System;
        this.coordinator.Released += OnCoordinatorReleased;
    }

    private void OnCoordinatorReleased()
    {
        // A slot freed anywhere in the process may make queued
        // work here eligible. Called with no coordinator lock
        // held; takes only this scheduler's gate.
        lock (gate)
        {
            if (disposed) return;
            Pump();
            FlushCompletions();
        }
    }

    public WorkHandle Enqueue(WorkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = EnqueueCore(
            id => new WorkHandle(id, request.Name, request.Generation) { Completion = tcs.Task },
            request.Name, request.PageKey, request.Generation, request.Urgency, request.Execution,
            async token => { await request.Run(token); return null; },
            request.DependsOn, request.Cancellation,
            result => tcs.TrySetResult(result),
            failure => tcs.TrySetException(failure),
            () => tcs.TrySetCanceled(),
            discard: null);
        return handle;
    }

    public WorkHandle<T> Enqueue<T>(WorkRequest<T> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discard = request.DiscardResult;
        var handle = (WorkHandle<T>)EnqueueCore(
            id => new WorkHandle<T>(id, request.Name, request.Generation) { Completion = tcs.Task, Result = tcs.Task },
            request.Name, request.PageKey, request.Generation, request.Urgency, request.Execution,
            async token => await request.Run(token),
            request.DependsOn, request.Cancellation,
            result => tcs.TrySetResult((T)result!),
            failure => tcs.TrySetException(failure),
            () => tcs.TrySetCanceled(),
            discard is null ? null : value => discard((T)value!));
        return handle;
    }

    private WorkHandle EnqueueCore(
        Func<long, WorkHandle> handleFactory,
        string name, object pageKey, int generation, WorkUrgency urgency, WorkExecution execution,
        Func<CancellationToken, Task<object?>> run, IReadOnlyList<WorkHandle>? dependsOn, CancellationToken callerToken,
        Action<object?> completeWith, Action<Exception> failWith, Action cancelCompletion,
        Action<object?>? discard)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var handle = handleFactory(++nextId);
            var cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken, shutdown.Token);
            var item = new Item
            {
                Handle = handle,
                PageKey = pageKey,
                Execution = execution,
                Urgency = urgency,
                Sequence = nextSequence++,
                EnqueuedAt = clock.GetUtcNow(),
                Run = run,
                DependsOn = dependsOn ?? [],
                Cts = cts,
                CompleteWith = completeWith,
                FailWith = failWith,
                CancelCompletion = cancelCompletion,
                Discard = discard,
            };
            handle.CancelAction = () => CancelItem(item, "caller");

            // A dependency already settled badly settles the item
            // before it queues.
            if (item.DependsOn.Any(d => d.State is WorkState.Failed or WorkState.Cancelled))
            {
                SettleCancelled(item, "dependency");
                FlushCompletions();
                return handle;
            }
            // ATOMIC REGISTRATION PROTOCOL: the caller-token
            // registration happens BEFORE the item can enter the
            // queue, and the settled check follows it under the
            // same lock. Register on an already-cancelled token —
            // including one cancelled in the window the previous
            // check-then-register order left open — runs the
            // callback inline, which settles the item here; the
            // settled check then keeps it out of the queue, so a
            // cancelled item is never queued, pumped or run. A
            // cancellation landing after Register blocks on the
            // gate until the item is queued, then settles it
            // through the normal queued path.
            BeforeRegisterHook?.Invoke();
            item.CallerRegistration = callerToken.Register(() => CancelItem(item, "caller"));
            if (item.Settled)
            {
                FlushCompletions();
                return handle;
            }
            int queuedForPage = queue.Count(i => ReferenceEquals(i.PageKey, pageKey));
            if (queuedForPage >= budget.MaxQueuedPerPage || queue.Count >= budget.MaxQueuedTotal)
            {
                trace?.OnWorkEvent(new WorkTraceEvent(handle.Id, name, generation, WorkTraceKind.Rejected, "queue full"));
                SettleCancelled(item, "queue full");
                FlushCompletions();
                return handle;
            }
            queue.Add(item);
            trace?.OnWorkEvent(new WorkTraceEvent(handle.Id, name, generation, WorkTraceKind.Queued, null));
            Pump();
            FlushCompletions();
            return handle;
        }
    }

    /// <summary>Completes when nothing is queued or running.
    /// Returns an already-completed task when the scheduler is
    /// idle. Never polls: the task is completed by the settle
    /// path itself.</summary>
    public Task WhenSettled
    {
        get
        {
            lock (gate)
            {
                if (queue.Count == 0 && runningIo + runningCpu + runningOwner == 0)
                    return Task.CompletedTask;
                settledTcs ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return settledTcs.Task;
            }
        }
    }

    public WorkSchedulerSnapshot Snapshot
    {
        get
        {
            lock (gate)
                return new WorkSchedulerSnapshot(queue.Count, runningIo, runningCpu, runningOwner,
                    settledCompleted, settledFailed, settledCancelled);
        }
    }

    private void CancelItem(Item item, string reason)
    {
        lock (gate)
        {
            if (item.Settled) return;
            item.Handle.CancelReason ??= reason;
            try { item.Cts.Cancel(); } catch (ObjectDisposedException) { }
            if (item.Handle.State == WorkState.Queued)
            {
                queue.Remove(item);
                SettleCancelled(item, reason);
                Pump();
                FlushCompletions();
            }
            // Running: the token is signalled; the runner settles
            // the item Cancelled when its task ends (contracts:
            // cancellation of running work is cooperative).
        }
    }

    private void SettleCancelled(Item item, string reason)
    {
        // Gate held, item not yet settled.
        item.Settled = true;
        item.Handle.State = WorkState.Cancelled;
        item.Handle.CancelReason = reason;
        settledCancelled++;
        trace?.OnWorkEvent(new WorkTraceEvent(item.Handle.Id, item.Handle.Name, item.Handle.Generation, WorkTraceKind.Cancelled, reason));
        pendingCompletions.Add(item.CancelCompletion);
        QueueDeferredDisposal(item);
        CascadeDependents(item);
        CheckSettled();
    }

    private void QueueDeferredDisposal(Item item)
    {
        // Gate held. The registration and the item's linked source
        // are disposed later, off the gate (see the field comment):
        // disposing a registration here could wait for a callback
        // that is itself waiting for this gate.
        deferredRegistrations.Add(item.CallerRegistration);
        deferredSources.Add(item.Cts);
        if (!disposalDrainPosted)
        {
            disposalDrainPosted = true;
            ThreadPool.QueueUserWorkItem(static s => ((BrowserWorkScheduler)s!).DrainDisposals(), this);
        }
    }

    private void DrainDisposals()
    {
        CancellationTokenRegistration[] regs;
        CancellationTokenSource[] srcs;
        lock (gate)
        {
            regs = deferredRegistrations.ToArray();
            deferredRegistrations.Clear();
            srcs = deferredSources.ToArray();
            deferredSources.Clear();
            disposalDrainPosted = false;
        }
        // Outside the gate: a Dispose may wait for a callback that
        // is entering CancelItem; that callback can now take the
        // gate freely and finish.
        foreach (var r in regs) r.Dispose();
        foreach (var s in srcs)
        {
            try { s.Dispose(); } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>Test/teardown seam: synchronously dispose every
    /// deferred registration and source. Safe to call when no
    /// scheduler lock is held by the calling thread.</summary>
    internal void DrainDisposalsSync() => DrainDisposals();

    private void CascadeDependents(Item cause)
    {
        // Queued items depending on a failed/cancelled item settle
        // Cancelled without running; the cascade recurses through
        // SettleCancelled.
        foreach (var dependent in queue.Where(i => i.DependsOn.Contains(cause.Handle)).ToArray())
        {
            queue.Remove(dependent);
            SettleCancelled(dependent, "dependency");
        }
    }

    private void CheckSettled()
    {
        if (queue.Count == 0 && runningIo + runningCpu + runningOwner == 0 && settledTcs is not null)
        {
            var tcs = settledTcs;
            settledTcs = null;
            tcs.TrySetResult();
        }
    }

    private int EffectiveUrgency(Item item)
    {
        var waited = clock.GetUtcNow() - item.EnqueuedAt;
        var bonus = (int)waited.TotalMinutes;
        return Math.Min((int)WorkUrgency.Urgent, (int)item.Urgency + Math.Max(0, bonus));
    }

    private bool WithinBudget(Item item)
    {
        // Per-page limits only. The TOTAL limits are the shared
        // coordinator's, acquired at dispatch (see Pump): they
        // are properties of the process, not of this scheduler.
        var perPage = runningByPage.TryGetValue(item.PageKey, out var counts) ? counts : (Io: 0, Cpu: 0);
        return item.Execution switch
        {
            WorkExecution.AsyncIo => perPage.Io < budget.MaxConcurrentIoPerPage,
            WorkExecution.IsolatedCpu => perPage.Cpu < budget.MaxConcurrentCpuPerPage,
            // Page-owner work is serialized by the owner's own
            // dispatcher; the scheduler does not add a bound.
            WorkExecution.PageOwner => true,
            _ => false,
        };
    }

    private void Pump()
    {
        // Dispatch every currently-eligible item, best first.
        // Called with the gate held after every state change.
        // A class whose process-wide coordinator slot is
        // unavailable is skipped for the rest of this pass; the
        // coordinator's Released event re-pumps when a slot frees.
        var blocked = new HashSet<WorkExecution>();
        while (true)
        {
            Item? best = null;
            foreach (var item in queue)
            {
                if (blocked.Contains(item.Execution)) continue;
                if (item.DependsOn.Any(d => d.State != WorkState.Completed)) continue;
                if (!WithinBudget(item)) continue;
                if (best is null
                    || EffectiveUrgency(item) > EffectiveUrgency(best)
                    || (EffectiveUrgency(item) == EffectiveUrgency(best) && item.Sequence < best.Sequence))
                    best = item;
            }
            if (best is null) return;
            queue.Remove(best);
            if (!coordinator.TryAcquire(best.Execution, budget))
            {
                queue.Add(best);
                blocked.Add(best.Execution);
                continue;
            }
            Dispatch(best);
        }
    }

    private void Dispatch(Item item)
    {
        item.Handle.State = WorkState.Running;
        var perPage = runningByPage.TryGetValue(item.PageKey, out var counts) ? counts : (Io: 0, Cpu: 0);
        switch (item.Execution)
        {
            case WorkExecution.AsyncIo: runningIo++; perPage.Io++; break;
            case WorkExecution.IsolatedCpu: runningCpu++; perPage.Cpu++; break;
            case WorkExecution.PageOwner: runningOwner++; break;
        }
        if (item.Execution != WorkExecution.PageOwner) runningByPage[item.PageKey] = perPage;
        trace?.OnWorkEvent(new WorkTraceEvent(item.Handle.Id, item.Handle.Name, item.Handle.Generation, WorkTraceKind.Started, null));
        Action start = () => _ = RunItemAsync(item);
        switch (item.Execution)
        {
            case WorkExecution.AsyncIo: ioExecutor.Start(start); break;
            case WorkExecution.IsolatedCpu: cpuExecutor.Start(start); break;
            case WorkExecution.PageOwner:
                if (ownerDispatch is not null) ownerDispatch(start);
                else start();
                break;
        }
    }

    private async Task RunItemAsync(Item item)
    {
        object? result = null;
        Exception? failure = null;
        var cancelled = false;
        try
        {
            result = await item.Run(item.Cts.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        catch (Exception ex) { failure = ex; }
        // A cancellation requested before the result is accepted
        // settles the item Cancelled even when the delegate
        // returned successfully (contracts: the owner would
        // discard a late result from cancelled work anyway).
        if (item.Cts.IsCancellationRequested) cancelled = true;

        object? discardPayload = null;
        var hasDiscard = false;
        lock (gate)
        {
            if (item.Settled) return; // cannot happen today; settle is single-path
            // Cancellation may have acquired the gate after the earlier
            // check but before settlement. Decide while holding the same
            // gate used by CancelItem, not from the stale pre-lock reading.
            if (item.Cts.IsCancellationRequested) cancelled = true;
            var perPage = runningByPage.TryGetValue(item.PageKey, out var counts) ? counts : (Io: 0, Cpu: 0);
            switch (item.Execution)
            {
                case WorkExecution.AsyncIo: runningIo--; perPage.Io--; break;
                case WorkExecution.IsolatedCpu: runningCpu--; perPage.Cpu--; break;
                case WorkExecution.PageOwner: runningOwner--; break;
            }
            if (item.Execution != WorkExecution.PageOwner) runningByPage[item.PageKey] = perPage;
            item.Settled = true;
            QueueDeferredDisposal(item);
            // A result produced but not delivered (the item
            // settled Cancelled) goes to the request's discard
            // path — invoked after the lock, below — so a native
            // payload is never dropped ownerless.
            if (cancelled && result is not null && item.Discard is not null)
            {
                discardPayload = result;
                hasDiscard = true;
            }
            if (cancelled)
            {
                item.Handle.State = WorkState.Cancelled;
                item.Handle.CancelReason ??= disposed ? "shutdown" : "caller";
                settledCancelled++;
                trace?.OnWorkEvent(new WorkTraceEvent(item.Handle.Id, item.Handle.Name, item.Handle.Generation, WorkTraceKind.Cancelled, item.Handle.CancelReason));
                // A produced result must be discarded before this handle
                // completes. Other threads can flush pendingCompletions
                // while the discard runs, so keep this completion private.
                if (!hasDiscard) pendingCompletions.Add(item.CancelCompletion);
                CascadeDependents(item);
            }
            else if (failure is not null)
            {
                item.Handle.State = WorkState.Failed;
                item.Handle.Error = failure;
                settledFailed++;
                trace?.OnWorkEvent(new WorkTraceEvent(item.Handle.Id, item.Handle.Name, item.Handle.Generation, WorkTraceKind.Failed, failure.GetType().Name));
                pendingCompletions.Add(() => item.FailWith(failure));
                CascadeDependents(item);
            }
            else
            {
                item.Handle.State = WorkState.Completed;
                settledCompleted++;
                trace?.OnWorkEvent(new WorkTraceEvent(item.Handle.Id, item.Handle.Name, item.Handle.Generation, WorkTraceKind.Completed, null));
                pendingCompletions.Add(() => item.CompleteWith(result));
            }
            Pump();
            CheckSettled();
            // Completions flush AFTER the discard, below: a
            // consumer awaiting this handle must observe the
            // undelivered result as already handed to its owner.
        }
        if (hasDiscard)
        {
            // Off the gate, on the runner's own flow: the discard
            // is the producer's disposal code (e.g. SKImage.Dispose)
            // — it never waits on scheduler callbacks, and a faulty
            // discard must not fault this fire-and-forget runner.
            try { item.Discard!(discardPayload); }
            catch { /* disposal is best-effort by contract */ }
            item.CancelCompletion();
        }
        // Release the process-wide slot AFTER the discard (so a
        // completion observer never sees the item settled before
        // its undelivered result changed hands) and OUTSIDE this
        // scheduler's gate: the release raises Released, whose
        // subscribers take their own schedulers' gates.
        coordinator.Release(item.Execution);
        lock (gate) FlushCompletions();
    }

    private void FlushCompletions()
    {
        // Gate held. Completion sources never run continuations
        // inline (RunContinuationsAsynchronously throughout).
        if (pendingCompletions.Count == 0) return;
        var actions = pendingCompletions.ToArray();
        pendingCompletions.Clear();
        foreach (var action in actions) action();
    }

    /// <summary>Cancels all queued work, signals running work,
    /// and rejects new enqueues. Nothing runs after teardown: a
    /// late executor callback finds its item settled by the
    /// shutdown path or settles it Cancelled itself.</summary>
    public void Dispose()
    {
        coordinator.Released -= OnCoordinatorReleased;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            try { shutdown.Cancel(); } catch (ObjectDisposedException) { }
            foreach (var item in queue.ToArray())
            {
                queue.Remove(item);
                SettleCancelled(item, "shutdown");
            }
            CheckSettled();
            FlushCompletions();
        }
        // Teardown flushes deferred disposals synchronously (the
        // caller holds no scheduler lock here); running items'
        // registrations drain via the posted drain when their
        // runners settle.
        DrainDisposals();
    }
}

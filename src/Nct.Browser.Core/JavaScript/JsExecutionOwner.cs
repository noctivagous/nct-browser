using Nct.Browser.Core.Debug;

namespace Nct.Browser.Core.JavaScript;

/// <summary>The per-context document-execution owner lifecycle
/// (scrolling programme, Report 8, WS2): an explicit, idempotent
/// state machine owned by the PageContext. Uncreated: no engine or
/// owner yet. Creating: creation claimed exactly once (concurrent
/// creation attempts are no-ops). PendingTransfer: the pipeline's
/// settle ran (or the owner was created) and the transfer is owed /
/// replayed but the owner has not claimed yet. Claimed: the owner
/// thread holds the engine claim and is the sole executor. Retiring:
/// disposal began; no new work is accepted. Retired: the owner loop
/// has exited and released the claim; a later creation starts a
/// FRESH lifecycle from Creating with no state carried over.</summary>
public enum OwnerLifecycleState
{
    Uncreated = 0,
    Creating = 1,
    PendingTransfer = 2,
    Claimed = 3,
    Retiring = 4,
    Retired = 5,
}

/// <summary>
/// The document-execution owner (scrolling programme, Report 5, WS1
/// prototype, behind NCT_OWNER_PUMP=1 at the view level): one
/// dedicated thread per page context that, after the ownership
/// transfer, is the only thread executing that page's task queue.
///
/// Lifecycle, mirroring the navigation pipeline:
///   1. Start() - called when the context publishes. The thread
///      exists but does NOT claim: navigation-time processing (the
///      pipeline's script stage, including the module settle loop)
///      still owns execution and pumps as before.
///   2. TransferToSettled() - called by the pipeline when the script
///      stage completes. The owner claims the engine (atomically
///      under the engine gate) and from then on every other pump
///      refuses. Work queued before the transfer stays queued in
///      the scheduler, so the transfer has no overlap and no gap.
///   3. Stop() - called when the context is disposed. The owner
///      stops accepting work: the signal hook is detached, the loop
///      exits after its current batch, and the engine's own Dispose
///      clears whatever remains queued, so retired-document work
///      can never execute against new state.
///
/// The wait is event-driven: the loop sleeps on an AutoResetEvent
/// that every task post and timer schedule signals (through the
/// scheduler's OnWorkAdded hook), with a timeout of the scheduler's
/// next due time. There is no polling interval and no busy spin;
/// LoopIterations is the observable proof (an idle settled page
/// costs a handful of iterations, not thousands).
///
/// One engine is one VM: a JavaScriptCoreEngine creates its own
/// JSContextGroup, and child frames run inside their parent's
/// engine (ChildFrame carries no engine of its own), so one owner
/// per PageContext matches the actual sharing boundary - related
/// contexts never share an event loop in this codebase.
/// </summary>
public sealed class JsExecutionOwner : IDisposable
{
    private readonly JavaScriptCoreEngine engine;
    private readonly Func<bool> isRetired;
    private readonly Action? onClaimed;
    private int lifecycleState = (int)OwnerLifecycleState.Creating;
    private readonly AutoResetEvent signal = new(false);
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> hostWork = new();
    private Thread? thread;
    private volatile bool transferred;
    private volatile bool stopped;
    private long loopIterations;
    private long hostItemsRun;
    // Signal-handle lifetime (Gate D completion fix): the handle is
    // disposed exactly once, and never while the owner thread can
    // still wait on it. DisposeSignalOnce arbitrates the claim; if
    // the thread outlives Stop's bounded join, the loop thread
    // itself disposes the handle as its final act (see Dispose).
    private int signalDisposeClaimed;

    public JsExecutionOwner(JavaScriptCoreEngine engine, Func<bool> isRetired, Action? onClaimed = null)
    {
        this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
        this.isRetired = isRetired ?? throw new ArgumentNullException(nameof(isRetired));
        this.onClaimed = onClaimed;
    }

    /// <summary>This owner's own lifecycle state (mirrors the owning
    /// context's state machine; the Retired state is sticky).</summary>
    public OwnerLifecycleState State => (OwnerLifecycleState)Volatile.Read(ref lifecycleState);

    private void TransitionTo(OwnerLifecycleState next)
    {
        // Idempotent: repeated transitions to the same or a terminal
        // state are no-ops, and nothing leaves Retired.
        while (true)
        {
            var cur = Volatile.Read(ref lifecycleState);
            if (cur == (int)OwnerLifecycleState.Retired) return;
            if (cur == (int)next) return;
            if (Interlocked.CompareExchange(ref lifecycleState, (int)next, cur) == cur) return;
        }
    }

    /// <summary>Main-loop iterations so far. The idle-liveness
    /// evidence: an idle page must keep this near zero growth.</summary>
    public long LoopIterations => Interlocked.Read(ref loopIterations);

    public bool IsRunning => thread is { IsAlive: true };

    /// <summary>True after TransferToSettled() and the claim.</summary>
    public bool HasClaimed => engine.OwnershipClaimed;

    /// <summary>Host-work items executed by this owner (Report 7,
    /// WS2 diagnostics).</summary>
    public long HostItemsRun => Interlocked.Read(ref hostItemsRun);

    /// <summary>Queues host work for the owner thread (scrolling
    /// programme, Report 7, WS2): document input posted by the UI
    /// thread. The post never waits and never executes anything -
    /// the item runs on the owner thread, under the engine gate,
    /// through the engine's RunOwnedHostWork. Items are drained
    /// before each task batch, and once more as the loop exits, so
    /// input addressed to a retiring document is observed and
    /// discarded by the item itself rather than executed late or
    /// dropped silently.</summary>
    public void PostHostWork(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        hostWork.Enqueue(work);
        Signal();
    }

    public void Start()
    {
        if (thread is not null) return;
        engine.EnableOwnerMode();
        engine.WorkAddedHook = Signal;
        thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "nct-document-owner",
        };
        thread.Start();
        BrowserDebugLog.Log("owner", "document-execution owner started (awaiting transfer)");
    }

    /// <summary>The navigation -&gt; settled transfer point. After this
    /// call the owner claims the engine and is its sole executor.</summary>
    public void TransferToSettled()
    {
        if (State is OwnerLifecycleState.Retiring or OwnerLifecycleState.Retired) return;
        TransitionTo(OwnerLifecycleState.PendingTransfer);
        transferred = true;
        Signal();
        BrowserDebugLog.Log("owner", "ownership transfer requested (navigation -> settled)");
    }

    /// <summary>Wakes the owner without executing anything. This is
    /// all the UI-thread pump does in owner mode: post/signal, never
    /// execute.</summary>
    public void Signal()
    {
        if (stopped) return;
        try { signal.Set(); }
        catch (ObjectDisposedException) { /* raced with Dispose */ }
    }

    /// <summary>Optional view-level tail the owner runs on its own
    /// thread after every iteration that executed document work
    /// (host input or queued tasks). The shell-timer pumps cannot
    /// cover this: when the owner is saturated they never win the
    /// engine gate, so gate-guarded tails starve exactly while the
    /// document mutates fastest. This hook runs where the work
    /// runs, so it needs no gate. It must be quick and must never
    /// throw (the loop guards it anyway): check a version and
    /// return when nothing changed.</summary>
    public Action? BatchCompletedHook;

    private void Loop()
    {
        try
        {
            LoopCore();
        }
        finally
        {
            // The loop thread is the signal handle's lifetime owner
            // once Start() has run: disposing it here, as the loop's
            // final act, is what makes Dispose() safe by
            // construction - after this point no thread can wait on
            // the handle, and before this point Dispose() never
            // disposes it (see Dispose).
            DisposeSignalOnce();
            if (stopped) TransitionTo(OwnerLifecycleState.Retired);
        }
    }

    private void LoopCore()
    {
        // Phase 1: wait for the transfer. Navigation-time processing
        // owns the engine until then; this thread must not execute
        // or even claim. Woken by TransferToSettled or Stop.
        while (!stopped && !transferred && !isRetired())
        {
            // A disposed signal is an exit signal, exactly as a
            // disposed engine object is in phase 2 below. Disposal
            // is safe by construction (see Dispose); this guard
            // keeps any future early-disposal path from turning
            // into an unhandled exception on this thread.
            try { signal.WaitOne(); }
            catch (ObjectDisposedException) { return; }
        }
        if (stopped || isRetired()) return;
        if (!engine.TryClaimOwnership())
        {
            BrowserDebugLog.Log("owner", "ownership claim failed (engine disposed or already claimed)");
            return;
        }
        TransitionTo(OwnerLifecycleState.Claimed);
        try { onClaimed?.Invoke(); } catch { /* a claim callback must never kill the owner loop */ }
        BrowserDebugLog.Log("owner", $"settled ownership claimed by thread {Environment.CurrentManagedThreadId}");

        // Phase 2: the settled loop. Host work (queued document
        // input) drains FIRST each iteration - input is document
        // work like any task, one item per engine stack so promise
        // checkpoints drain between items exactly as between tasks.
        // Then due tasks run in batches; the loop sleeps until
        // signalled or the next timer comes due.
        while (!stopped && !isRetired())
        {
            Interlocked.Increment(ref loopIterations);
            var hostBefore = Interlocked.Read(ref hostItemsRun);
            var claimLost = false;
            while (hostWork.TryDequeue(out var item))
            {
                if (stopped || isRetired()) { hostWork.Enqueue(item); break; }
                try { engine.RunOwnedHostWork(item); }
                catch (ObjectDisposedException) { claimLost = true; break; }
                catch (InvalidOperationException) { claimLost = true; break; } // claim lost (engine teardown race)
                Interlocked.Increment(ref hostItemsRun);
            }
            if (claimLost) break;
            int ran;
            try { ran = engine.RunTasksOwned(64); }
            catch (ObjectDisposedException) { break; }
            catch (InvalidOperationException) { break; } // claim lost (engine teardown race)
            if (stopped || isRetired()) break;
            if (ran > 0 || Interlocked.Read(ref hostItemsRun) != hostBefore)
            {
                try { BatchCompletedHook?.Invoke(); }
                catch { /* a view tail must never kill the owner loop */ }
            }
            if (!hostWork.IsEmpty) continue; // input arrived during the batch
            var dueIn = engine.NextWorkDueIn();
            if (dueIn == TimeSpan.Zero) continue; // more work already due
            var wait = dueIn is null
                ? Timeout.InfiniteTimeSpan
                : dueIn.Value < TimeSpan.Zero ? TimeSpan.Zero : dueIn.Value;
            try { signal.WaitOne(wait); }
            catch (ObjectDisposedException) { break; } // disposed signal = exit (see phase 1)
        }
        // Exit drain: input still queued belongs to a document that
        // is going away. Run it through the gate one last time so
        // each item observes the retirement and discards itself
        // deterministically (the view's items count and drop retired
        // input; they never touch a retired document's state). If
        // the engine itself is already gone, RunOwnedHostWork
        // returns without invoking the item, and whatever remains
        // dies with the document, unexecuted by design.
        while (hostWork.TryDequeue(out var item))
        {
            try { engine.RunOwnedHostWork(item); }
            catch { break; }
            Interlocked.Increment(ref hostItemsRun);
        }
        engine.ReleaseOwnership();
        BrowserDebugLog.Log("owner", "document-execution owner stopped");
    }

    /// <summary>Stops accepting retired-document work and ends the
    /// loop. Joins briefly; a long-running callback is bounded by
    /// the engine gate discipline that already governs Dispose, and
    /// the background thread never blocks process exit.</summary>
    public void Stop()
    {
        if (stopped) return;
        stopped = true;
        TransitionTo(OwnerLifecycleState.Retiring);
        try { signal.Set(); } catch (ObjectDisposedException) { }
        engine.WorkAddedHook = null;
        thread?.Join(TimeSpan.FromSeconds(2));
        // Safe release: the thread is background, so a callback that
        // outlives the join cannot block process exit; the state
        // only reaches Retired once the loop has actually exited
        // (otherwise it stays Retiring, honestly).
        if (thread is null || !thread.IsAlive) TransitionTo(OwnerLifecycleState.Retired);
    }

    /// <summary>Stops the owner and releases the signal handle -
    /// exactly once, and never while the owner thread can still
    /// wait on it. If no thread was ever started, the handle is
    /// disposed here. If a thread exists, ITS loop disposes the
    /// handle as its final act (Loop's finally): a thread that is
    /// still alive - inside a callback longer than Stop's bounded
    /// 2 s join - therefore can never touch a disposed handle, and
    /// a thread that has exited has already disposed it (a dead
    /// thread's finally has run by construction). The pre-fix code
    /// disposed the handle unconditionally after the join, and a
    /// still-alive owner thread then waited on the disposed handle:
    /// the unhandled ObjectDisposedException that killed the Checks
    /// process in the Gate D completion pass (run gd-cand9).</summary>
    public void Dispose()
    {
        Stop();
        if (thread is null) DisposeSignalOnce();
        // Otherwise the loop thread owns the handle (see above);
        // disposing it here could race a live thread's waits, which
        // is exactly the defect this shape removes.
    }

    private void DisposeSignalOnce()
    {
        if (Interlocked.Exchange(ref signalDisposeClaimed, 1) == 0)
            signal.Dispose();
    }
}



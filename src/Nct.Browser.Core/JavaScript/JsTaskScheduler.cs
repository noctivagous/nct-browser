using Nct.Browser.Core.Debug;

namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// One engine's task queue and timer table: the core of the IJsEngine
/// scheduling contract. Posted tasks run FIFO; timers are promoted into the
/// queue in due-time order when pumped; an interval timer re-arms from its
/// previous due time (clamped to now) after each firing. A task that throws
/// is recorded in Errors and never stops the pump. Clear drops everything
/// pending — disposal is total cancellation.
///
/// All access is serialized by the owning engine's call lock (the same lock
/// that serializes evaluation), so this class takes no lock of its own.
///
/// Timer nesting follows the HTML timeout initialization steps: a timer
/// scheduled while a timer callback runs nests one level deeper than
/// that timer; anything scheduled outside a timer callback nests at
/// level 0. Past level 5 the timeout clamps to 4 ms, for one-shot due
/// times and for interval re-arms alike (an interval keeps the nesting
/// level it was created with — it does not grow on every firing).
/// One deliberate limit: the engine drains promise jobs while the timer
/// callback is still on the stack, so a timer scheduled from a
/// queueMicrotask callback inherits the outer timer's level here rather
/// than resetting to 0. Distinguishing that case would need a microtask
/// hook the JavaScriptCore C API does not expose.
/// </summary>
internal sealed class JsTaskScheduler
{
    /// <summary>Timeout clamp for deeply nested timers (HTML, 4 ms).</summary>
    public static readonly TimeSpan NestingClamp = TimeSpan.FromMilliseconds(4);

    /// <summary>Nesting levels above this clamp (HTML: nesting level > 5).</summary>
    public const int MaxUnclampedNesting = 5;

    private sealed class TimerEntry
    {
        public required int Id;
        public required TimeSpan Due;
        public required TimeSpan? Interval;
        public required Action Callback;
        public bool Cancelled;
        public int Nesting;
    }

    private readonly Queue<Action> tasks = new();
    private readonly List<TimerEntry> timers = [];
    private readonly Dictionary<int, TimerEntry> liveTimers = [];
    // Diagnostic (NCT_SPIN_TRACE=1): boundary lines for non-returning
    // execution — timer promotions and task starts, capped so a task-level
    // spin cannot flood the log (first 200, then every 1000th).
    private static readonly bool SpinTrace =
        Environment.GetEnvironmentVariable("NCT_SPIN_TRACE") == "1";
    private long spinSeq;

    private void SpinLog(string what)
    {
        if (!SpinTrace) return;
        var n = ++spinSeq;
        if (n <= 200 || n % 1000 == 0)
            BrowserDebugLog.Log("spin", $"#{n} {what}");
    }

    private readonly TimeProvider clock;
    private readonly long clockOrigin;
    private int nextTimerId;
    // Nesting level of the timer callback currently running, if any.
    // Schedule reads it to nest one level deeper; tasks and script
    // evaluation outside a timer callback schedule at level 0.
    private int? activeTimerNesting;

    public JsTaskScheduler(TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        clockOrigin = this.clock.GetTimestamp();
    }

    private TimeSpan Now => clock.GetElapsedTime(clockOrigin, clock.GetTimestamp());

    /// <summary>Errors thrown by tasks and timer callbacks, in order.</summary>
    public List<string> Errors { get; } = [];

    public int PendingCount => tasks.Count + timers.Count(t => !t.Cancelled);

    /// <summary>Raised whenever new work arrives (a posted task or a
    /// scheduled timer). The document-execution owner (scrolling
    /// programme Report 5, WS1) waits on this instead of polling:
    /// producers signal, the owner wakes. Invoked under the engine
    /// gate, so the hook must only signal, never run work.</summary>
    public Action? OnWorkAdded { get; set; }

    /// <summary>True when posted tasks are waiting to run.</summary>
    public bool HasQueuedTasks => tasks.Count > 0;

    /// <summary>Time until the next live timer is due, or null when
    /// no timer is pending. A queued task or an already-due timer
    /// reports zero — the owner's wait can end immediately. This is
    /// the one scheduler query the owner loop needs: it sleeps until
    /// the earlier of the next signal and the next due time.</summary>
    public TimeSpan? NextDueIn
    {
        get
        {
            if (tasks.Count > 0) return TimeSpan.Zero;
            TimeSpan? best = null;
            foreach (var entry in timers)
            {
                if (entry.Cancelled) continue;
                var dueIn = entry.Due - Now;
                if (best is null || dueIn < best) best = dueIn;
            }
            if (best is null) return null;
            return best < TimeSpan.Zero ? TimeSpan.Zero : best;
        }
    }

    public void Post(Action task)
    {
        tasks.Enqueue(task);
        OnWorkAdded?.Invoke();
    }

    public int Schedule(Action callback, TimeSpan delay, TimeSpan? interval = null)
    {
        var nesting = activeTimerNesting.HasValue ? activeTimerNesting.Value + 1 : 0;
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        if (interval < TimeSpan.Zero) interval = TimeSpan.Zero;
        if (nesting > MaxUnclampedNesting)
        {
            if (delay < NestingClamp) delay = NestingClamp;
            if (interval < NestingClamp) interval = NestingClamp;
        }
        var entry = new TimerEntry
        {
            Id = ++nextTimerId,
            Due = Now + delay,
            Interval = interval,
            Callback = callback,
            Nesting = nesting,
        };
        timers.Add(entry);
        liveTimers.Add(entry.Id, entry);
        OnWorkAdded?.Invoke();
        return entry.Id;
    }

    public void Cancel(int id)
    {
        if (liveTimers.Remove(id, out var entry)) entry.Cancelled = true;
        timers.RemoveAll(t => t.Cancelled);
    }

    public bool IsLive(int id) => liveTimers.ContainsKey(id);

    /// <summary>Drops every queued task and timer. Nothing pending ever
    /// runs after this — the teardown guarantee of the contract.</summary>
    public void Clear()
    {
        tasks.Clear();
        timers.Clear();
        liveTimers.Clear();
    }

    /// <summary>Promotes due timers, then runs up to maxTasks tasks,
    /// invoking afterTask (the microtask checkpoint) after each. Returns
    /// how many tasks ran. Promotion order is stable in due time, so
    /// timers due together run in schedule order. A timer callback
    /// runs with its entry's nesting level active, so timers it
    /// schedules nest one deeper; an interval re-arms from its
    /// previous due time (clamped to now) at its own level.</summary>
    public int RunDue(int maxTasks, Action afterTask)
    {
        var now = Now;
        foreach (var entry in timers.Where(t => !t.Cancelled && t.Due <= now).OrderBy(t => t.Due).ToArray())
        {
            if (entry.Interval is { } interval)
            {
                entry.Due += interval;
                if (entry.Due <= now) entry.Due = now + interval;
            }
            else timers.Remove(entry);
            var callback = entry.Callback;
            var nesting = entry.Nesting;
            SpinLog($"timer {entry.Id} promoted (interval={(entry.Interval is { } iv ? iv.TotalMilliseconds + "ms" : "once")}, nesting={nesting})");
            tasks.Enqueue(() =>
            {
                if (entry.Cancelled) return;
                if (entry.Interval is null) liveTimers.Remove(entry.Id);
                var outer = activeTimerNesting;
                activeTimerNesting = nesting;
                try { callback(); }
                catch (Exception ex) { Errors.Add(ex.Message); }
                finally { activeTimerNesting = outer; }
            });
        }
        timers.RemoveAll(t => t.Cancelled);

        var ran = 0;
        while (ran < maxTasks && tasks.Count > 0)
        {
            var task = tasks.Dequeue();
            SpinLog($"task run (pending={tasks.Count})");
            try { task(); }
            catch (Exception ex) { Errors.Add(ex.Message); }
            ran++;
            afterTask();
        }
        return ran;
    }
}

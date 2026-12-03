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
/// </summary>
internal sealed class JsTaskScheduler
{
    private sealed class TimerEntry
    {
        public required int Id;
        public required TimeSpan Due;
        public required TimeSpan? Interval;
        public required Action Callback;
        public bool Cancelled;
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

    public JsTaskScheduler(TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        clockOrigin = this.clock.GetTimestamp();
    }

    private TimeSpan Now => clock.GetElapsedTime(clockOrigin, clock.GetTimestamp());

    /// <summary>Errors thrown by tasks and timer callbacks, in order.</summary>
    public List<string> Errors { get; } = [];

    public int PendingCount => tasks.Count + timers.Count(t => !t.Cancelled);

    public void Post(Action task) => tasks.Enqueue(task);

    public int Schedule(Action callback, TimeSpan delay, TimeSpan? interval = null)
    {
        var entry = new TimerEntry
        {
            Id = ++nextTimerId,
            Due = Now + (delay < TimeSpan.Zero ? TimeSpan.Zero : delay),
            Interval = interval,
            Callback = callback,
        };
        timers.Add(entry);
        liveTimers.Add(entry.Id, entry);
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
    /// how many tasks ran.</summary>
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
            SpinLog($"timer {entry.Id} promoted (interval={(entry.Interval is { } iv ? iv.TotalMilliseconds + "ms" : "once")})");
            tasks.Enqueue(() =>
            {
                if (entry.Cancelled) return;
                if (entry.Interval is null) liveTimers.Remove(entry.Id);
                try { callback(); }
                catch (Exception ex) { Errors.Add(ex.Message); }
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

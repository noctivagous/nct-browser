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
        public required DateTime DueUtc;
        public required TimeSpan? Interval;
        public required Action Callback;
        public bool Cancelled;
    }

    private readonly Queue<Action> tasks = new();
    private readonly List<TimerEntry> timers = [];
    private int nextTimerId;

    /// <summary>Errors thrown by tasks and timer callbacks, in order.</summary>
    public List<string> Errors { get; } = [];

    public int PendingCount => tasks.Count + timers.Count(t => !t.Cancelled);

    public void Post(Action task) => tasks.Enqueue(task);

    public int Schedule(Action callback, TimeSpan delay, TimeSpan? interval = null)
    {
        var entry = new TimerEntry
        {
            Id = ++nextTimerId,
            DueUtc = DateTime.UtcNow + (delay < TimeSpan.Zero ? TimeSpan.Zero : delay),
            Interval = interval,
            Callback = callback,
        };
        timers.Add(entry);
        return entry.Id;
    }

    public void Cancel(int id)
    {
        foreach (var entry in timers)
            if (entry.Id == id) entry.Cancelled = true;
        timers.RemoveAll(t => t.Cancelled);
    }

    public bool IsLive(int id) => timers.Any(t => t.Id == id && !t.Cancelled);

    /// <summary>Drops every queued task and timer. Nothing pending ever
    /// runs after this — the teardown guarantee of the contract.</summary>
    public void Clear()
    {
        tasks.Clear();
        timers.Clear();
    }

    /// <summary>Promotes due timers, then runs up to maxTasks tasks,
    /// invoking afterTask (the microtask checkpoint) after each. Returns
    /// how many tasks ran.</summary>
    public int RunDue(int maxTasks, Action afterTask)
    {
        var now = DateTime.UtcNow;
        foreach (var entry in timers.Where(t => !t.Cancelled && t.DueUtc <= now).OrderBy(t => t.DueUtc).ToArray())
        {
            if (entry.Interval is { } interval)
            {
                entry.DueUtc += interval;
                if (entry.DueUtc <= now) entry.DueUtc = now + interval;
            }
            else timers.Remove(entry);
            var callback = entry.Callback;
            tasks.Enqueue(() =>
            {
                try { callback(); }
                catch (Exception ex) { Errors.Add(ex.Message); }
            });
        }
        timers.RemoveAll(t => t.Cancelled);

        var ran = 0;
        while (ran < maxTasks && tasks.Count > 0)
        {
            var task = tasks.Dequeue();
            try { task(); }
            catch (Exception ex) { Errors.Add(ex.Message); }
            ran++;
            afterTask();
        }
        return ran;
    }
}

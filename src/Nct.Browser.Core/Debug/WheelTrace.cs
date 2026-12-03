using System.Diagnostics;

namespace Nct.Browser.Core.Debug;

/// <summary>Env-gated (NCT_WHEEL_TRACE=1) boundary tracing for the
/// scrolling programme: a monotonic millisecond clock and the managed
/// thread id on every line, so the wheel -> dispatch -> gate ->
/// offset -> paint boundaries can be correlated from the debug log
/// alone. Inert when the variable is unset: every call site either
/// checks Enabled or calls Log, which checks it.</summary>
public static class WheelTrace
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("NCT_WHEEL_TRACE") == "1";
    private static readonly Stopwatch Epoch = Stopwatch.StartNew();

    public static void Log(string message)
    {
        if (!Enabled) return;
        BrowserDebugLog.Log("wheeltrace", $"t={Epoch.ElapsedMilliseconds} tid={Environment.CurrentManagedThreadId} {message}");
    }
}

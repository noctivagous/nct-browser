using System.Diagnostics;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.Debug;

// Opt-in scoping instrumentation. Process private bytes include native heaps,
// runtime reservations and other threads; they are not native allocation totals.
public static class ImportProbe
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("NCT_IMPORT_PROBE") == "1";
    public readonly record struct Sample(long Ticks, long Allocated, long Managed, long Committed, long Private, long WorkingSet);
    public static Sample Capture()
    {
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        return new(Stopwatch.GetTimestamp(), GC.GetTotalAllocatedBytes(false), GC.GetTotalMemory(false),
            GC.GetGCMemoryInfo().TotalCommittedBytes, p.PrivateMemorySize64, p.WorkingSet64);
    }
    public static void Write(string phase, Sample a, Sample b) => BrowserDebugLog.Log("import-probe",
        $"{phase} ms={(b.Ticks-a.Ticks)*1000.0/Stopwatch.Frequency:F3} allocated={b.Allocated-a.Allocated} " +
        $"managed={a.Managed},{b.Managed} gc_committed={a.Committed},{b.Committed} " +
        $"private={a.Private},{b.Private} working_set={a.WorkingSet},{b.WorkingSet}");

    public sealed class TimedParser(IHtmlByteParser inner) : IHtmlByteParser
    {
        public Sample Start, End;
        public ParsedHtml Parse(ReadOnlyMemory<byte> bytes, string? encodingOverride)
        {
            Start = Capture();
            var result = inner.Parse(bytes, encodingOverride);
            End = Capture();
            Write("parser-total", Start, End);
            return result;
        }
    }
}

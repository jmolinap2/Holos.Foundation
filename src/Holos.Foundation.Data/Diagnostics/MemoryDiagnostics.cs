using System.Diagnostics;

namespace Holos.Foundation.Data.Diagnostics;

/// <summary>Process-wide managed allocations during an interval, including background work.</summary>
public readonly record struct PerformanceSample(TimeSpan Elapsed, long AllocatedBytes);

public static class MemoryDiagnostics
{
    public static async Task<PerformanceSample> MeasureAsync(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        long start = GC.GetTotalAllocatedBytes(precise: true);
        long timestamp = Stopwatch.GetTimestamp();
        await operation().ConfigureAwait(false);
        var elapsed = Stopwatch.GetElapsedTime(timestamp);
        return new(elapsed, GC.GetTotalAllocatedBytes(precise: true) - start);
    }
}

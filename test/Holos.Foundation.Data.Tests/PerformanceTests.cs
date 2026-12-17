using Holos.Foundation.Data.Diagnostics;
using Xunit;

namespace Holos.Foundation.Data.Tests;

public class PerformanceTests
{
    private static PerformanceSample Sample(long ticks, long bytes) => new(TimeSpan.FromTicks(ticks), bytes);

    [Fact]
    public void Median_is_independent_per_metric_and_does_not_overflow()
    {
        Assert.Equal(Sample(3, 8), PerformanceRegressionGuard.Median([Sample(3, 12), Sample(1, 8), Sample(999, 2)]));
        Assert.Equal(Sample(2, long.MaxValue - 1), PerformanceRegressionGuard.Median(
            [Sample(1, long.MaxValue), Sample(3, long.MaxValue - 2)]));
        Assert.Throws<ArgumentException>(() => PerformanceRegressionGuard.Median([]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PerformanceRegressionGuard.Median([Sample(1, -1)]));
    }

    [Fact]
    public void Independent_limits_allow_exact_boundary_and_reject_single_metric_regressions()
    {
        void Check(long time, long bytes) =>
            PerformanceRegressionGuard.EnsureWithin(Sample(time, bytes), Sample(100, 100), .25m, .10m);
        Check(125, 110);
        Check(0, 0);
        Assert.Throws<InvalidOperationException>(() => Check(126, 0));
        Assert.Throws<InvalidOperationException>(() => Check(0, 111));
        Assert.Throws<InvalidOperationException>(() =>
            PerformanceRegressionGuard.EnsureWithin(Sample(0, 1), default, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PerformanceRegressionGuard.EnsureWithin(default, default, -1, 0));
    }

    [Fact]
    public async Task Includes_allocations_across_await_and_propagates_failures()
    {
        var sample = await MemoryDiagnostics.MeasureAsync(async () =>
        {
            await Task.Yield();
            GC.KeepAlive(new byte[8192]);
        });
        Assert.True(sample.AllocatedBytes >= 8192);
        Assert.True(sample.Elapsed >= TimeSpan.Zero);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MemoryDiagnostics.MeasureAsync(() => throw new InvalidOperationException()));
    }
}

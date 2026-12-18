namespace Holos.Foundation.Data.Diagnostics;

/// <summary>Checks the median of repeated measurements against explicit caller-defined budgets.</summary>
public static class PerformanceRegressionGuard
{
    public static PerformanceSample Median(IEnumerable<PerformanceSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var data = samples.ToArray();
        if (data.Length == 0) throw new ArgumentException("At least one sample is required.", nameof(samples));
        foreach (var sample in data) Validate(sample);
        return new(TimeSpan.FromTicks(Middle(data.Select(s => s.Elapsed.Ticks))),
            Middle(data.Select(s => s.AllocatedBytes)));
    }

    public static void EnsureWithin(PerformanceSample measured, PerformanceSample baseline,
        decimal timeTolerance, decimal allocationTolerance)
    {
        Validate(measured);
        Validate(baseline);
        ArgumentOutOfRangeException.ThrowIfNegative(timeTolerance);
        ArgumentOutOfRangeException.ThrowIfNegative(allocationTolerance);

        if (Exceeded(measured.Elapsed.Ticks, baseline.Elapsed.Ticks, timeTolerance)
            || Exceeded(measured.AllocatedBytes, baseline.AllocatedBytes, allocationTolerance))
            throw new InvalidOperationException(
                $"Performance regression. Measured {measured}, baseline {baseline}, " +
                $"time tolerance {timeTolerance:P2}, allocation tolerance {allocationTolerance:P2}.");
    }

    private static bool Exceeded(long actual, long baseline, decimal tolerance)
        => actual > baseline && (baseline == 0 || (decimal)(actual - baseline) / baseline > tolerance);

    private static void Validate(PerformanceSample sample)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sample.Elapsed, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(sample.AllocatedBytes);
    }

    /// <summary>Calcula la mediana sin sumar los dos valores centrales, evitando desbordamiento.</summary>
    private static long Middle(IEnumerable<long> values)
    {
        var sorted = values.Order().ToArray();
        var lower = sorted[(sorted.Length - 1) / 2];
        return lower + (sorted[sorted.Length / 2] - lower) / 2;
    }
}

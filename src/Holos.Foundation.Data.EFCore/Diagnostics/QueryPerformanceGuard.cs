using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Holos.Foundation.Data.EFCore.Diagnostics;

public readonly record struct QueryMetrics(long Commands, long SlowCommands, long RepeatedCommands,
    TimeSpan TotalDuration, TimeSpan MaxDuration, bool FingerprintLimitReached)
{
    public void EnsureBudget(long maxCommands)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxCommands);
        if (Commands > maxCommands)
            throw new InvalidOperationException($"Command budget exceeded: {Commands} > {maxCommands}.");
    }
}

/// <summary>Una instancia por operación medida. No guarda SQL ni valores de parámetros.</summary>
public sealed class QueryPerformanceGuard : DbCommandInterceptor
{
    private readonly Lock _gate = new();
    private readonly HashSet<int> _seen = [];
    private readonly TimeSpan _slowThreshold;
    private readonly int _maxFingerprints;
    private QueryMetrics _metrics;

    public QueryPerformanceGuard(TimeSpan slowThreshold, int maxFingerprints = 256)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slowThreshold, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFingerprints);
        _slowThreshold = slowThreshold;
        _maxFingerprints = maxFingerprints;
    }

    public QueryMetrics Snapshot()
    {
        lock (_gate) return _metrics;
    }

    /// <summary>
    /// Acumula las métricas bajo bloqueo y cuenta repeticiones por huella del SQL; limita las huellas
    /// retenidas para que medir consultas distintas no haga crecer el conjunto sin límite.
    /// </summary>
    private void Record(DbCommand command, TimeSpan duration)
    {
        var hash = StringComparer.Ordinal.GetHashCode(command.CommandText);
        lock (_gate)
        {
            var repeated = _seen.Contains(hash);
            var skipped = !repeated && _seen.Count >= _maxFingerprints;
            if (!skipped && !repeated) _seen.Add(hash);
            var m = _metrics;
            _metrics = new(m.Commands + 1, m.SlowCommands + (duration >= _slowThreshold ? 1 : 0),
                m.RepeatedCommands + (repeated ? 1 : 0), m.TotalDuration + duration,
                duration > m.MaxDuration ? duration : m.MaxDuration, m.FingerprintLimitReached || skipped);
        }
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Record(command, eventData.Duration);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        DbDataReader result, CancellationToken cancellationToken = default)
        => new(ReaderExecuted(command, eventData, result));

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        Record(command, eventData.Duration);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        object? result, CancellationToken cancellationToken = default)
        => new(ScalarExecuted(command, eventData, result));

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Record(command, eventData.Duration);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        int result, CancellationToken cancellationToken = default)
        => new(NonQueryExecuted(command, eventData, result));
}

using Holos.Foundation.Data.EFCore.Diagnostics;
using Holos.Foundation.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Holos.Foundation.Data.Tests;

public class DataTests
{
    private static DbContext Open(QueryPerformanceGuard guard)
    {
        var db = new DbContext(new DbContextOptionsBuilder().UseSqlite("Data Source=:memory:")
            .AddInterceptors(guard).Options);
        db.Database.OpenConnection();
        return db;
    }

    [Fact]
    public async Task Counts_sync_and_async_commands_and_checks_budget_after_execution()
    {
        var guard = new QueryPerformanceGuard(TimeSpan.Zero);
        await using var db = Open(guard);
        db.Database.ExecuteSqlRaw("CREATE TABLE demo (id INT)");
        await db.Database.ExecuteSqlRawAsync("INSERT INTO demo VALUES (1)");
        var query = db.Database.SqlQueryRaw<int>("SELECT id FROM demo");
        Assert.Equal([1], query.ToArray());
        var values = await query.ToArrayAsync();
        Assert.Equal([1], values);
        var metrics = guard.Snapshot();
        Assert.Equal(4, metrics.Commands);
        Assert.Equal(4, metrics.SlowCommands);
        Assert.Equal(1, metrics.RepeatedCommands);
        Assert.True(metrics.TotalDuration >= metrics.MaxDuration);
        metrics.EnsureBudget(4);
        Assert.Throws<InvalidOperationException>(() => metrics.EnsureBudget(3));
    }

    [Fact]
    public async Task Bounds_tracking_without_losing_command_counts_or_sharing_metrics()
    {
        var guard = new QueryPerformanceGuard(TimeSpan.FromDays(1), 1);
        await using var db = Open(guard);
        await db.Database.ExecuteSqlRawAsync("SELECT 1");
        await db.Database.ExecuteSqlRawAsync("SELECT 2");
        await db.Database.ExecuteSqlRawAsync("SELECT 1");
        var metrics = guard.Snapshot();
        Assert.True(metrics.FingerprintLimitReached);
        Assert.Equal(3, metrics.Commands);
        Assert.Equal(1, metrics.RepeatedCommands);
        Assert.Equal(0, metrics.SlowCommands);
        Assert.Equal(0, new QueryPerformanceGuard(TimeSpan.Zero).Snapshot().Commands);
    }

    [Fact]
    public async Task Batches_stream_in_order_including_partial_tail()
    {
        List<IReadOnlyList<int>> batches = [];
        var count = await BulkSeedRunner.RunAsync(Enumerable.Range(1, 5), 2, (batch, _) =>
        {
            batches.Add(batch);
            return Task.CompletedTask;
        });
        Assert.Equal(5, count);
        Assert.Equal([2, 2, 1], batches.Select(b => b.Count));
        Assert.Equal(Enumerable.Range(1, 5), batches.SelectMany(b => b));
        Assert.Equal(0, await BulkSeedRunner.RunAsync(Array.Empty<int>(), 2, (_, _) => throw new Exception()));
    }

    [Fact]
    public async Task Array_batches_keep_snapshots_and_support_covariance()
    {
        var input = new[] { "a", "b", "c" };
        List<IReadOnlyList<string>> batches = [];
        await BulkSeedRunner.RunAsync(input, 2, async (batch, _) =>
        {
            await Task.Yield();
            batches.Add(batch);
        });
        input[0] = "changed";
        Assert.Equal(["a", "b", "c"], batches.SelectMany(b => b));
        Assert.Equal(3, await BulkSeedRunner.RunAsync<object>(input, 2, (_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task Cancellation_and_failure_stop_before_reading_another_batch()
    {
        static IEnumerable<int> Source()
        {
            yield return 1;
            throw new Exception("Read past first batch");
        }
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BulkSeedRunner.RunAsync(Source(), 1,
            (_, _) => { cts.Cancel(); return Task.CompletedTask; }, cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => BulkSeedRunner.RunAsync(Source(), 1,
            (_, _) => throw new InvalidOperationException()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => BulkSeedRunner.RunAsync(Source(), 0,
            (_, _) => Task.CompletedTask));
    }
}

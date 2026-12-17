using Holos.Foundation.Data.Seeding;
using Xunit;

namespace Holos.Foundation.Data.Tests;

public class StreamingTests
{
    [Fact]
    public async Task Waits_for_each_batch_and_flushes_the_tail()
    {
        var consumed = new List<int>();
        async IAsyncEnumerable<int> Rows()
        {
            yield return 1;
            await Task.Yield();
            yield return 2;
            Assert.Equal([1, 2], consumed);
            yield return 3;
        }
        long count = await BulkSeedRunner.RunStreamAsync(Rows(), 2, async (batch, _) =>
        {
            await Task.Yield();
            consumed.AddRange(batch);
        });
        Assert.Equal(3, count);
        Assert.Equal([1, 2, 3], consumed);
    }

    [Fact]
    public async Task Cancellation_disposes_reader_without_reading_ahead()
    {
        using var cts = new CancellationTokenSource();
        bool disposed = false;
        async IAsyncEnumerable<int> Rows()
        {
            try
            {
                await Task.Yield();
                yield return 1;
                throw new Exception("Unexpected read");
            }
            finally { disposed = true; }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BulkSeedRunner.RunStreamAsync(Rows(), 1,
            (_, _) => { cts.Cancel(); return Task.CompletedTask; }, cts.Token));
        Assert.True(disposed);
    }
}

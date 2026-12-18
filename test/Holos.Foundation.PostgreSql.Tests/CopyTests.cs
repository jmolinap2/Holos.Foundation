using Holos.Foundation.Data.PostgreSql;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Xunit;

public class CopyTests
{
    private sealed class TestContext(DbContextOptions<TestContext> options) : DbContext(options);

    [Fact]
    public async Task Rejects_bad_columns_before_opening_connection()
    {
        var options = new DbContextOptionsBuilder<TestContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options;
        await using var context = new TestContext(options);
        Func<Npgsql.NpgsqlBinaryImporter, int, CancellationToken, ValueTask> writer = (_, _, _) => ValueTask.CompletedTask;
        await Assert.ThrowsAsync<ArgumentException>(() => PostgresCopy.ImportAsync(context, "public", "t", [], new[] { 1 }, writer));
        await Assert.ThrowsAsync<ArgumentException>(() => PostgresCopy.ImportAsync(context, "public", "t", ["Id", "Id"], new[] { 1 }, writer));
        await Assert.ThrowsAsync<ArgumentException>(() => PostgresCopy.ImportAsync(context, "public", "t", ["x\0y"], new[] { 1 }, writer));
    }

    [Fact]
    public async Task Copy_uses_transaction_and_cancels_incomplete_import()
    {
        var connectionString = Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES");
        Assert.False(string.IsNullOrWhiteSpace(connectionString), "Set HOLOS_TEST_POSTGRES to an isolated PostgreSQL database.");
        var options = new DbContextOptionsBuilder<TestContext>().UseNpgsql(connectionString).Options;
        await using var context = new TestContext(options);
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync("CREATE TEMP TABLE \"Copy Test\" (\"Id\" integer NOT NULL, \"Name\" text)");
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            var count = await PostgresCopy.ImportAsync(context, "pg_temp", "Copy Test", ["Id", "Name"],
                new[] { (1, "uno"), (2, "dos") }, async (writer, row, ct) =>
                {
                    await writer.WriteAsync(row.Item1, NpgsqlDbType.Integer, ct);
                    await writer.WriteAsync(row.Item2, NpgsqlDbType.Text, ct);
                });
            Assert.Equal(2UL, count);
            Assert.Equal(2, await context.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM \"Copy Test\"").SingleAsync());
            await transaction.RollbackAsync();
        }
        Assert.Equal(0, await context.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM \"Copy Test\"").SingleAsync());
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await PostgresCopy.ImportAsync(context, "pg_temp", "Copy Test", ["Id"], new[] { 3 },
                async (writer, value, ct) => await writer.WriteAsync(value, NpgsqlDbType.Integer, ct));
            await transaction.CommitAsync();
        }
        Assert.Equal(1, await context.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM \"Copy Test\"").SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PostgresCopy.ImportAsync(context, "pg_temp", "Copy Test", ["Id"], new[] { 1, 2 },
                async (writer, value, ct) =>
                {
                    if (value == 2) throw new InvalidOperationException("failure");
                    await writer.WriteAsync(value, NpgsqlDbType.Integer, ct);
                }));
        Assert.Equal(1, await context.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM \"Copy Test\"").SingleAsync());
    }
}

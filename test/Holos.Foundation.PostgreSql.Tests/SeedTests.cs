using System.Diagnostics;
using Holos.Foundation.PostgreSql;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using Xunit;
using Xunit.Abstractions;

public class SeedTests(ITestOutputHelper output)
{
    private sealed record Entry(int TenantId, long CompanyId, int Code, decimal Amount);

    private sealed class SeedDb : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) =>
            options.UseNpgsql(Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES")
                ?? throw new InvalidOperationException("Set HOLOS_TEST_POSTGRES"));

        protected override void OnModelCreating(ModelBuilder model) =>
            model.Entity<Entry>().ToTable("Catalog", "pg_temp").HasKey(x => new { x.TenantId, x.CompanyId, x.Code });

        public async Task InitializeAsync()
        {
            await Database.OpenConnectionAsync();
            await Database.ExecuteSqlRawAsync("""
                CREATE TEMP TABLE "Catalog" (
                    "TenantId" integer, "CompanyId" bigint, "Code" integer, "Amount" numeric(24,6) NOT NULL,
                    PRIMARY KEY ("TenantId", "CompanyId", "Code"))
                """);
        }
    }

    private static Task<ulong> Copy(SeedDb db, IEnumerable<Entry> rows, CancellationToken token = default) =>
        PostgresCopy.ImportAsync(db, "pg_temp", "Catalog", ["TenantId", "CompanyId", "Code", "Amount"], rows,
            async (writer, row, ct) =>
            {
                await writer.WriteAsync(row.TenantId, NpgsqlDbType.Integer, ct);
                await writer.WriteAsync(row.CompanyId, NpgsqlDbType.Bigint, ct);
                await writer.WriteAsync(row.Code, NpgsqlDbType.Integer, ct);
                await writer.WriteAsync(row.Amount, NpgsqlDbType.Numeric, ct);
            }, token);

    [Fact]
    public async Task Independent_sessions_keep_their_own_values_and_decimal_precision()
    {
        async Task Run(int tenant)
        {
            await using var db = new SeedDb();
            await db.InitializeAsync();
            Entry[] rows = [new(tenant, 1, 10, -123456789012345.123456m), new(tenant, 2, 10, 0.000001m)];
            Assert.Equal(2UL, await Copy(db, rows));
            Assert.Equal(rows, await db.Set<Entry>().AsNoTracking().OrderBy(x => x.CompanyId).ToArrayAsync());
        }
        await Task.WhenAll(Run(1), Run(2));
    }

    [Fact]
    public async Task Cancelled_batch_leaves_connection_usable_without_partial_rows()
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        using var cancel = new CancellationTokenSource();
        IEnumerable<Entry> Rows()
        {
            yield return new(1, 1, 1, 10);
            cancel.Cancel();
            yield return new(1, 1, 2, 20);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Copy(db, Rows(), cancel.Token));
        Assert.False(await db.Set<Entry>().AnyAsync());
    }

    [Fact]
    public async Task Compare_seed_strategies_with_identical_rows()
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        var rows = Enumerable.Range(1, 500).Select(i => new Entry(7, 42, i, i * 1.234567m)).ToArray();
        string[] names = ["EF per row", "EF batch", "COPY"];
        var samples = names.Select(_ => new List<double>()).ToArray();
        for (int round = 0; round <= 6; round++)
        for (int position = 0; position < names.Length; position++)
        {
            int mode = (position + round) % names.Length;
            await using var tx = await db.Database.BeginTransactionAsync();
            var timer = Stopwatch.StartNew();
            if (mode == 0)
            {
                foreach (var row in rows)
                {
                    db.Add(row);
                    await db.SaveChangesAsync();
                }
            }
            else if (mode == 1)
            {
                db.AddRange(rows);
                await db.SaveChangesAsync();
            }
            else
            {
                await Copy(db, rows);
            }
            timer.Stop();
            if (round > 0) samples[mode].Add(timer.Elapsed.TotalMilliseconds);
            Assert.Equal(rows, await db.Set<Entry>().AsNoTracking().OrderBy(x => x.Code).ToArrayAsync());
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
        }
        for (int i = 0; i < names.Length; i++)
        {
            samples[i].Sort();
            output.WriteLine($"{names[i]} median 500 rows: {(samples[i][2] + samples[i][3]) / 2:F3} ms");
        }
    }
}

using System.Diagnostics;
using Holos.Foundation.Data.EFCore.Diagnostics;
using Holos.Foundation.Data.PostgreSql;
using Column = Holos.Foundation.Data.PostgreSql.PostgresBulk.Column;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Xunit;
using Xunit.Abstractions;

public class SeedTests(ITestOutputHelper output)
{
    private sealed record Entry(int TenantId, long CompanyId, int Code, decimal Amount);

    private sealed class SeedDb(QueryPerformanceGuard? guard = null) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
        {
            if (guard != null) options.AddInterceptors(guard);
            options.UseNpgsql(Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES")
                ?? throw new InvalidOperationException("Set HOLOS_TEST_POSTGRES"));
        }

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
            WriteEntry, token);

    private static async ValueTask WriteEntry(NpgsqlBinaryImporter writer, Entry row, CancellationToken ct)
    {
        await WriteKey(writer, row, ct);
        await writer.WriteAsync(row.Amount, NpgsqlDbType.Numeric, ct);
    }

    private static async ValueTask WriteKey(NpgsqlBinaryImporter writer, Entry row, CancellationToken ct)
    {
        await writer.WriteAsync(row.TenantId, NpgsqlDbType.Integer, ct);
        await writer.WriteAsync(row.CompanyId, NpgsqlDbType.Bigint, ct);
        await writer.WriteAsync(row.Code, NpgsqlDbType.Integer, ct);
    }

    private static readonly string[] Keys = ["TenantId", "CompanyId", "Code"];

    [Fact]
    public async Task Arrays_require_transaction_complete_keys_and_equal_lengths()
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        Column[] keys = [Column.Constant("TenantId", NpgsqlDbType.Integer, 1),
            Column.Constant("CompanyId", NpgsqlDbType.Bigint, 2L),
            Column.Values("Code", NpgsqlDbType.Integer, new[] { 1, 2 })];
        Task<int> Write(Column[] scope, params decimal[] amounts) =>
            PostgresBulk.UpsertArraysAsync(db, "pg_temp", "Catalog", scope,
                [Column.Values("Amount", NpgsqlDbType.Numeric, amounts)]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Write(keys, 1, 2));
        await using var tx = await db.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => Write(keys[1..], 1, 2));
        await Assert.ThrowsAsync<ArgumentException>(() => Write(keys, 1));
        Assert.Equal(2, await Write(keys, 1, 2));
        Assert.Equal(2, await Write(keys, 3, 4));
        Assert.Equal([new Entry(1, 2, 1, 3), new Entry(1, 2, 2, 4)],
            await db.Set<Entry>().AsNoTracking().OrderBy(x => x.Code).ToArrayAsync());
        await tx.RollbackAsync();
        Assert.False(await db.Set<Entry>().AnyAsync());
    }

    [Fact]
    public async Task Array_upsert_waits_for_a_concurrent_insert_then_updates()
    {
        await using var first = new SeedDb();
        await using var second = new SeedDb();
        var table = $"race_{Guid.NewGuid():N}";
        await first.Database.OpenConnectionAsync();
        await using var command = first.Database.GetDbConnection().CreateCommand();
        // Identificador generado exclusivamente por la prueba. Las dos sesiones necesitan la misma tabla.
        command.CommandText = $"CREATE TABLE public.{table} (id int PRIMARY KEY, amount int)";
        await command.ExecuteNonQueryAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var ct = timeout.Token;
            Task<int> Write(SeedDb db, int amount) => PostgresBulk.UpsertArraysAsync(db, "public", table,
                [Column.Values("id", NpgsqlDbType.Integer, new[] { 1 })],
                [Column.Constant("amount", NpgsqlDbType.Integer, amount)], ct);
            await using var a = await first.Database.BeginTransactionAsync(ct);
            await using var b = await second.Database.BeginTransactionAsync(ct);
            Assert.Equal(1, await Write(first, 10));
            int pid = ((NpgsqlConnection)second.Database.GetDbConnection()).ProcessID;
            var pending = Write(second, 20);
            // Esperar al bloqueo real, sin depender de la velocidad de la máquina.
            while (!pending.IsCompleted && !await first.Database.SqlQuery<bool>(
                $"SELECT pg_backend_pid() = ANY(pg_blocking_pids({pid})) AS \"Value\"").SingleAsync(ct))
                await Task.Delay(10, ct);
            Assert.False(pending.IsCompleted);
            await a.CommitAsync(ct);
            Assert.Equal(1, await pending);
            await b.CommitAsync(ct);
            command.CommandText = $"SELECT amount FROM public.{table}";
            Assert.Equal(20, await command.ExecuteScalarAsync(ct));
        }
        finally
        {
            command.CommandText = $"DROP TABLE public.{table}";
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Synchronization_skips_unchanged_and_missing_rows_and_deletes_only_explicit_keys()
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        Entry[] original = [new(1, 1, 1, 1), new(1, 1, 2, 2), new(2, 1, 1, 3)];
        Entry[] incoming = [new(1, 1, 1, 7), original[1], new(1, 1, 3, 8)];
        await Copy(db, original);
        await using var tx = await db.Database.BeginTransactionAsync();
        Task<int> Sync() => PostgresBulk.SynchronizeAsync(db, "pg_temp", "Catalog", Keys, ["Amount"], incoming, WriteEntry);
        Assert.Equal(2, await Sync());
        Assert.Equal(0, await Sync());
        Assert.Equal(0, await PostgresBulk.DeleteAsync(db, "pg_temp", "Catalog", Keys, Array.Empty<Entry>(), WriteKey));
        Assert.Equal(1, await PostgresBulk.DeleteAsync(db, "pg_temp", "Catalog", Keys, original.Take(1), WriteKey));
        var remaining = await db.Set<Entry>().AsNoTracking().OrderBy(x => x.TenantId).ThenBy(x => x.Code).ToArrayAsync();
        Assert.Equal([incoming[1], incoming[2], original[2]], remaining);
        await tx.RollbackAsync();
        Assert.Equal(3, await db.Set<Entry>().CountAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Bulk_writes_respect_composite_keys_and_caller_rollback(bool insert)
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        Entry[] original = [new(1, 1, 1, 5), new(1, 2, 1, 6), new(2, 1, 1, 7)];
        Entry[] changes = [new(1, 1, 1, -123456789012345.123456m), new(1, 1, 2, 0.000001m)];
        await Copy(db, original);
        await using var tx = await db.Database.BeginTransactionAsync();
        int affected = insert
            ? await PostgresBulk.UpsertAsync(db, "pg_temp", "Catalog", Keys, ["Amount"], changes, WriteEntry)
            : await PostgresBulk.UpdateAsync(db, "pg_temp", "Catalog", Keys, ["Amount"], changes, WriteEntry);
        Assert.Equal(insert ? 2 : 1, affected);
        var query = db.Set<Entry>().AsNoTracking().OrderBy(x => x.TenantId).ThenBy(x => x.CompanyId).ThenBy(x => x.Code);
        Assert.Equal(changes.Take(affected).Concat(original.Skip(1)), await query.ToArrayAsync());
        await tx.RollbackAsync();
        Assert.Equal(original, await query.ToArrayAsync());
    }

    [Fact]
    public async Task Bulk_requires_transaction_and_complete_key_before_enumerating()
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        var rows = Enumerable.Range(1, 1).Select<int, Entry>(_ => throw new Exception("Read input"));
        Task Run(string[] keys) => PostgresBulk.UpdateAsync(db, "pg_temp", "Catalog", keys, ["Amount"], rows, WriteEntry);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(Keys));
        await using var tx = await db.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => Run(["Code"]));
        await Assert.ThrowsAsync<ArgumentException>(() => Run(["Code", "Code"]));
        Assert.False(await db.Set<Entry>().AnyAsync());
    }

    [Fact]
    public async Task Duplicate_source_keys_fail_and_rollback_restores_connection()
    {
        await using var db = new SeedDb();
        await db.InitializeAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        Entry[] rows = [new(1, 1, 1, 1), new(1, 1, 1, 2)];
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            PostgresBulk.UpsertAsync(db, "pg_temp", "Catalog", Keys, ["Amount"], rows, WriteEntry));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        await tx.RollbackAsync();
        Assert.False(await db.Set<Entry>().AnyAsync());
    }

    [Fact]
    public async Task Counts_repeated_parameterized_queries_but_not_native_copy()
    {
        var guard = new QueryPerformanceGuard(TimeSpan.FromSeconds(1));
        await using var db = new SeedDb(guard);
        await db.InitializeAsync();
        var before = guard.Snapshot();
        await Copy(db, [new(1, 1, 1, 10)]);
        Assert.Equal(before, guard.Snapshot());
        for (var tenant = 1; tenant <= 2; tenant++)
            Assert.Equal(tenant == 1, await db.Set<Entry>().AnyAsync(x => x.TenantId == tenant));
        var after = guard.Snapshot();
        Assert.Equal(before.Commands + 2, after.Commands);
        Assert.Equal(before.RepeatedCommands + 1, after.RepeatedCommands);
    }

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

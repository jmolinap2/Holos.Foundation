using System.Text.Json;
using Holos.Foundation.Data.Diagnostics;
using Holos.Foundation.Data.Seeding;
using Holos.Foundation.Data.PostgreSql;
using Column = Holos.Foundation.Data.PostgreSql.PostgresBulk.Column;
using Npgsql;
using NpgsqlTypes;
using Microsoft.EntityFrameworkCore;

var results = new Dictionary<string, PerformanceSample>();
if (args.Length != 0 && (args.Length != 2 || args[0] is not ("--record" or "--check")))
    throw new ArgumentException("Expected --record file.json or --check file.json");
var input = Enumerable.Range(1, 100_000).ToArray();
long sum = 0;
Task Consume(IReadOnlyList<int> batch, CancellationToken token)
{
    for (int i = 0; i < batch.Count; i++) sum += batch[i];
    return Task.CompletedTask;
}

foreach (var size in new[] { 500, 5000 })
{
    await Measure($"Array {size}", async () =>
    {
        sum = 0;
        await BulkSeedRunner.RunAsync(input, size, Consume);
    }, () =>
    {
        if (sum != 5_000_050_000L) throw new Exception("Invalid batch sum");
        return Task.CompletedTask;
    }, 31);
}

var connection = Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES");
if (!string.IsNullOrWhiteSpace(connection)) await MeasurePostgres(connection);
if (args is ["--record", var path])
{
    using var file = File.Open(path, FileMode.CreateNew);
    JsonSerializer.Serialize(file, results, new JsonSerializerOptions { WriteIndented = true });
}
else if (args is ["--check", var baseline])
{
    var budgets = JsonSerializer.Deserialize<Dictionary<string, PerformanceSample>>(File.ReadAllText(baseline));
    if (budgets == null || !results.Keys.ToHashSet().SetEquals(budgets.Keys))
        throw new InvalidDataException("Baseline scenarios differ. Check HOLOS_TEST_POSTGRES.");
    foreach (var (name, sample) in results)
    {
        Console.WriteLine($"Checking {name}");
        PerformanceRegressionGuard.EnsureWithin(sample, budgets[name], 0.25m, 0.10m);
    }
}

async Task MeasurePostgres(string connection)
{
    await using var db = new CatalogDb(connection);
    await db.Database.OpenConnectionAsync();
    await db.Database.ExecuteSqlRawAsync("""
    CREATE TEMP TABLE catalog ("Tenant" int, "Code" int, "Amount" numeric(24,6) NOT NULL,
        PRIMARY KEY ("Tenant", "Code"))
    """);
    var target = Enumerable.Range(1, 500).Select(i => new Item(1, i, i * 1.234567m)).ToArray();
    foreach (bool insert in new[] { false, true })
    {
        await db.Database.ExecuteSqlRawAsync("TRUNCATE pg_temp.catalog");
        db.AddRange(target.Take(insert ? 250 : 500).Select(x => x with { Amount = 0 }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        async Task Ef()
        {
            var existing = await db.Set<Item>().Where(x => x.Tenant == 1).ToDictionaryAsync(x => x.Code);
            foreach (var row in target)
            {
                if (existing.TryGetValue(row.Code, out var item))
                    db.Entry(item).CurrentValues.SetValues(row);
                else if (insert) db.Add(row);
            }
            await db.SaveChangesAsync();
        }

        async Task Validate()
        {
            var result = await db.Set<Item>().AsNoTracking().OrderBy(x => x.Code).ToArrayAsync();
            if (!result.SequenceEqual(target)) throw new Exception("Incorrect results");
        }

        string scenario = insert ? "Upsert" : "Update";
        await Measure(scenario + " EF", Ef, Validate, 11, db);
        await Measure(scenario + " COPY", () => insert
            ? PostgresBulk.UpsertAsync(db, "pg_temp", "catalog", ["Tenant", "Code"], ["Amount"], target, Write)
            : PostgresBulk.UpdateAsync(db, "pg_temp", "catalog", ["Tenant", "Code"], ["Amount"], target, Write),
            Validate, 11, db);
        if (insert)
            await Measure("Upsert UNNEST", () => PostgresBulk.UpsertArraysAsync(db, "pg_temp", "catalog",
                [Column.Constant("Tenant", NpgsqlDbType.Integer, 1),
                 Column.Values("Code", NpgsqlDbType.Integer, target.Select(x => x.Code).ToArray())],
                [Column.Values("Amount", NpgsqlDbType.Numeric, target.Select(x => x.Amount).ToArray())]),
                Validate, 11, db);
    }

}

static async ValueTask Write(NpgsqlBinaryImporter writer, Item item, CancellationToken ct)
{
    await writer.WriteAsync(item.Tenant, NpgsqlDbType.Integer, ct);
    await writer.WriteAsync(item.Code, NpgsqlDbType.Integer, ct);
    await writer.WriteAsync(item.Amount, NpgsqlDbType.Numeric, ct);
}

async Task Measure(string name, Func<Task> run, Func<Task> validate, int rounds, DbContext? db = null)
{
    var samples = new List<PerformanceSample>();
    for (int i = -4; i < rounds; i++)
    {
        await using var tx = db == null ? null : await db.Database.BeginTransactionAsync();
        var sample = await MemoryDiagnostics.MeasureAsync(run);
        await validate();
        if (tx != null) await tx.RollbackAsync();
        db?.ChangeTracker.Clear();
        if (i < 0) continue;
        samples.Add(sample);
    }
    var median = PerformanceRegressionGuard.Median(samples);
    results.Add(name, median);
    Console.WriteLine($"{name}: median {median.Elapsed.TotalMilliseconds:F4} ms, {median.AllocatedBytes} B");
}

record Item(int Tenant, int Code, decimal Amount);

sealed class CatalogDb(string connection) : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder builder) => builder.UseNpgsql(connection);
    protected override void OnModelCreating(ModelBuilder model) =>
        model.Entity<Item>().ToTable("catalog", "pg_temp").HasKey(x => new { x.Tenant, x.Code });
}

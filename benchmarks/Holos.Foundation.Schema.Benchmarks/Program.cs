using Holos.Foundation.Data.Diagnostics;
using Holos.Foundation.Data.PostgreSql;
using HolosCoreOps.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql;

if (args is not (["--disposable"] or ["--disposable", "prepare" or "ef" or "plan"]))
    throw new ArgumentException("Use --disposable [prepare|ef|plan] on an isolated PostgreSQL server.");
var admin = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set HOLOS_TEST_POSTGRES")) { Database = "postgres", Pooling = false };
if (admin.Host is not ("127.0.0.1" or "localhost" or "::1"))
    throw new InvalidOperationException("Only local test servers are supported.");
string file = Path.Combine(AppContext.BaseDirectory, "probe.plan");
if (args.Length == 2)
{
    if (args[1] == "prepare")
    {
        using var source = Context("postgres");
        File.WriteAllBytes(file, SchemaBootstrapper.Prepare(source).Export());
        return;
    }
    var target = $"holos_probe_{Guid.NewGuid():N}";
    try
    {
        var measured = await MemoryDiagnostics.MeasureAsync(async () =>
        {
            await using var db = Context(target);
            if (args[1] == "ef") db.Database.Migrate();
            else
            {
                var bytes = await File.ReadAllBytesAsync(file);
                await SchemaBootstrapper.LoadTrusted(db, bytes).CreateAsync(db);
            }
        });
        Console.WriteLine($"{args[1]} {measured.Elapsed.TotalMilliseconds:F2} ms {measured.AllocatedBytes} B");
        await using var check = Context(target);
        if (!check.Database.GetMigrations().SequenceEqual(check.Database.GetAppliedMigrations()))
            throw new InvalidOperationException("Migration history mismatch");
        await check.Database.OpenConnectionAsync();
        var entries = await Snapshot((NpgsqlConnection)check.Database.GetDbConnection());
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(entries));
        Console.WriteLine($"{entries.Length} entries {Convert.ToHexString(hash)}");
    }
    finally
    {
        await using var cleanup = new NpgsqlConnection(admin.ConnectionString);
        await cleanup.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {target}", cleanup);
        await drop.ExecuteNonQueryAsync();
    }
    return;
}
await using var control = new NpgsqlConnection(admin.ConnectionString);
await control.OpenAsync();
using var generator = Context("postgres");
SchemaBootstrapper plan = null!;
var generation = await MemoryDiagnostics.MeasureAsync(() =>
{
    plan = SchemaBootstrapper.Prepare(generator);
    return Task.CompletedTask;
});
Console.WriteLine($"Generation {generation}, chars={plan.ScriptLength}, migrations={generator.Database.GetMigrations().Count()}");
var samples = new[] { new List<PerformanceSample>(), new List<PerformanceSample>() };
string[]? reference = null;
for (int round = 0; round <= 5; round++)
for (int i = 0; i < 2; i++)
{
    int mode = (round + i) % 2;
    string name = $"holos_probe_{Guid.NewGuid():N}";
    try
    {
        await using var db = Context(name);
        var sample = await MemoryDiagnostics.MeasureAsync(async () =>
        {
            if (mode == 0) db.Database.Migrate();
            else await plan.CreateAsync(db);
        });
        Console.WriteLine($"{round} {(mode == 0 ? "EF" : "SQL")} {sample.Elapsed.TotalMilliseconds:F2} ms {sample.AllocatedBytes} B");
        if (round > 0) samples[mode].Add(sample);
        if (!db.Database.GetMigrations().SequenceEqual(db.Database.GetAppliedMigrations()))
            throw new InvalidOperationException("Migration history mismatch");
        await db.Database.OpenConnectionAsync();
        var schema = await Snapshot((NpgsqlConnection)db.Database.GetDbConnection());
        reference ??= schema;
        if (!reference.SequenceEqual(schema))
            throw new InvalidOperationException($"Catalog mismatch: {reference.Except(schema).FirstOrDefault()} / {schema.Except(reference).FirstOrDefault()}");
        Console.WriteLine($"Compared {schema.Length} entries.");
    }
    finally
    {
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {name}", control);
        await drop.ExecuteNonQueryAsync();
    }
}
Console.WriteLine($"EF {PerformanceRegressionGuard.Median(samples[0])}");
Console.WriteLine($"SQL {PerformanceRegressionGuard.Median(samples[1])}");

HolosCoreOpsDbContext Context(string name)
{
    var options = new DbContextOptionsBuilder<HolosCoreOpsDbContext>();
    HolosCoreOpsDbContextConfigurer.Configure(options, new NpgsqlConnectionStringBuilder(admin.ConnectionString)
        { Database = name }.ConnectionString);
    return new HolosCoreOpsDbContext(options.Options);
}

static async Task<string[]> Snapshot(NpgsqlConnection connection)
{
    await using var command = new NpgsqlCommand("""
        -- Capture user-defined relations once so each catalog section describes the same object set.
        WITH objects AS (
            SELECT c.oid, c.relkind, format('%I.%I', n.nspname, c.relname) AS name
            FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_%'
        )
        SELECT relkind::text, name FROM objects
        -- Include column shape and generated/default expressions, not just table names.
        UNION ALL
        SELECT 'column', concat_ws('|',o.name,a.attnum,a.attname,format_type(a.atttypid,a.atttypmod),
            a.attnotnull,a.attidentity,a.attgenerated,pg_get_expr(d.adbin,d.adrelid))
        FROM objects o JOIN pg_attribute a ON a.attrelid=o.oid
        LEFT JOIN pg_attrdef d ON d.adrelid=o.oid AND d.adnum=a.attnum
        WHERE a.attnum>0 AND NOT a.attisdropped AND o.relkind IN ('r','p','v')
        -- Add constraints, indexes, views, triggers, sequences and routines to the structural snapshot.
        UNION ALL
        SELECT 'constraint', concat_ws('|',o.name,c.conname,pg_get_constraintdef(c.oid),c.convalidated)
        FROM objects o JOIN pg_constraint c ON c.conrelid=o.oid
        UNION ALL SELECT 'index',pg_get_indexdef(oid) FROM objects WHERE relkind='i'
        UNION ALL SELECT 'view',pg_get_viewdef(oid) FROM objects WHERE relkind IN ('v','m')
        UNION ALL SELECT 'trigger',pg_get_triggerdef(t.oid) FROM objects o JOIN pg_trigger t ON t.tgrelid=o.oid
        WHERE NOT t.tgisinternal
        UNION ALL SELECT 'sequence',concat_ws('|',o.name,s.seqstart,s.seqincrement,s.seqmax,s.seqmin,s.seqcache,s.seqcycle)
        FROM objects o JOIN pg_sequence s ON s.seqrelid=o.oid
        UNION ALL SELECT 'function',pg_get_functiondef(p.oid) FROM pg_proc p JOIN pg_namespace n ON p.pronamespace=n.oid
        WHERE p.prokind IN ('f','p') AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_%'
        """, connection);
    var rows = new List<string>();
    var tables = new List<string>();
    await using (var reader = await command.ExecuteReaderAsync())
    {
        while (await reader.ReadAsync())
        {
            string kind = reader.GetString(0), value = reader.GetString(1);
            rows.Add($"{kind}:{value}");
            if (kind == "r") tables.Add(value);
        }
    }
    foreach (string table in tables)
    {
        // Names are quoted by format('%I.%I') in the catalog query.
        // Hash rows in stable order and keep only the digest in the benchmark snapshot.
        command.CommandText = $"SELECT md5(coalesce(string_agg(v, ',' ORDER BY v), '')) FROM (SELECT to_jsonb(t)::text AS v FROM {table} t) q";
        rows.Add($"data:{table}:{await command.ExecuteScalarAsync()}");
    }
    return rows.Order(StringComparer.Ordinal).ToArray();
}

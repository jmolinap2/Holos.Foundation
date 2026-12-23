using System.Diagnostics;
using System.Runtime.InteropServices;
using Npgsql;

if (args.Length is < 2 or > 3 || args[0] is not ("csharp" or "cpp" or "rust"))
    throw new ArgumentException("Expected csharp|cpp|rust and row count [copy|direct|merge]");
var mode = args.Length == 3 ? args[2] : "copy";
string engine = args[0];
int count = int.Parse(args[1]);
if (count is <= 0 or > 1000000) throw new ArgumentOutOfRangeException(nameof(count));
var rows = Enumerable.Range(1, count).Select(i => new Row(1, i, i * 1234567L)).ToArray();
string connectionString = Environment.GetEnvironmentVariable("BENCH_POSTGRES")
    ?? throw new InvalidOperationException("BENCH_POSTGRES is required");
string nativeConnection = Environment.GetEnvironmentVariable("BENCH_LIBPQ")
    ?? throw new InvalidOperationException("BENCH_LIBPQ is required");
using var db = await Database.Open(engine, connectionString, nativeConnection);
var persistent = Environment.GetEnvironmentVariable("BENCH_PERSISTENT") == "1";
string schema = "bench_" + Guid.NewGuid().ToString("N");
if (persistent)
    await db.Execute($"CREATE SCHEMA {schema}; SET search_path TO {schema}");
await db.Execute($"""
    CREATE {(persistent ? "" : "TEMP")} TABLE catalog (tenant integer, code integer, micros bigint NOT NULL, PRIMARY KEY(tenant,code));
    """);
if (mode == "copy")
    await db.Execute("CREATE TEMP TABLE stage (tenant integer, code integer, micros bigint, PRIMARY KEY(tenant,code))");
else
    await db.PrepareBatch(mode, count);
if (Environment.GetEnvironmentVariable("BENCH_VERIFY") == "1")
{
    await db.Execute("BEGIN");
    await db.Upsert(rows);
    await db.Validate(count);
    await db.Execute("ROLLBACK");
    await db.ValidateEmpty();
    await db.Execute("BEGIN");
    await db.Upsert(rows);
    await db.Execute("COMMIT");
    await db.Validate(count);
    Console.WriteLine($"{engine},{mode},rollback and commit verified");
    return;
}
var reset = $"TRUNCATE {(mode == "copy" ? "catalog, stage" : "catalog")}; INSERT INTO catalog SELECT 1, i, 0 FROM generate_series(1, {count / 2}) AS i";
var samples = new List<double>();
var rss = new List<long>();
using var process = Process.GetCurrentProcess();
long allocated = 0;
for (int iteration = -8; iteration < 30; iteration++)
{
    await db.Execute(reset);
    var start = Stopwatch.GetTimestamp();
    long before = GC.GetTotalAllocatedBytes(false);
    await db.Upsert(rows);
    var elapsed = Stopwatch.GetElapsedTime(start);
    long used = GC.GetTotalAllocatedBytes(false) - before;
    await db.Validate(count);
    if (iteration >= 0) {
        samples.Add(elapsed.TotalMilliseconds);
        allocated += used;
        process.Refresh();
        rss.Add(process.WorkingSet64);
    }
}
samples.Sort();
rss.Sort();
if (persistent)
    await db.Execute($"DROP TABLE {schema}.catalog; DROP SCHEMA {schema}");
Console.WriteLine(FormattableString.Invariant($"{engine},{mode},{count},{(samples[14]+samples[15])/2:F4},{samples[28]:F4},{allocated / samples.Count},{process.PeakWorkingSet64},{(rss[14]+rss[15])/2}"));

[StructLayout(LayoutKind.Sequential)]
readonly record struct Row(int Tenant, int Code, long Micros);

sealed class Database : IDisposable
{
    private readonly string engine;
    private readonly NpgsqlConnection? managed;
    private readonly IntPtr native;
    private Database(string engine, NpgsqlConnection? managed, IntPtr native)
        => (this.engine, this.managed, this.native) = (engine, managed, native);

    public static async Task<Database> Open(string engine, string managedConnection, string nativeConnection)
    {
        if (engine == "csharp")
        {
            var connection = new NpgsqlConnection(managedConnection);
            await connection.OpenAsync();
            return new Database(engine, connection, IntPtr.Zero);
        }
        var handle = engine == "cpp" ? Cpp.Connect(nativeConnection) : Rust.Connect(nativeConnection);
        if (handle == IntPtr.Zero) throw new InvalidOperationException("libpq connection failed");
        return new Database(engine, null, handle);
    }

    public async Task Execute(string sql)
    {
        if (managed is not null)
        {
            await using var command = new NpgsqlCommand(sql, managed);
            await command.ExecuteNonQueryAsync();
            return;
        }
        int result = engine == "cpp" ? Cpp.Execute(native, sql) : Rust.Execute(native, sql);
        if (result != 0) throw new InvalidOperationException("libpq command failed");
    }

    private NpgsqlCommand? batch;
    private int[] tenants = [], codes = [];
    private long[] amounts = [];
    private byte[]? buffer;

    public async Task PrepareBatch(string mode, int count)
    {
        const string input = "unnest($1::int[], $2::int[], $3::bigint[]) AS s(tenant,code,micros)";
        string sql = mode switch
        {
            "direct" => $"INSERT INTO catalog SELECT * FROM {input} ON CONFLICT (tenant,code) DO UPDATE SET micros = excluded.micros",
            "merge" => $"""
                MERGE INTO catalog t USING {input} ON t.tenant=s.tenant AND t.code=s.code
                WHEN MATCHED THEN UPDATE SET micros=s.micros
                WHEN NOT MATCHED THEN INSERT VALUES (s.tenant,s.code,s.micros)
                """,
            _ => throw new ArgumentException("Unknown mode")
        };
        if (managed is null)
        {
            buffer = new byte[60 + 28 * count];
            await Execute("PREPARE bulk_write AS " + sql);
            return;
        }
        tenants = new int[count];
        codes = new int[count];
        amounts = new long[count];
        batch = new NpgsqlCommand(sql, managed);
        batch.Parameters.AddWithValue(tenants);
        batch.Parameters.AddWithValue(codes);
        batch.Parameters.AddWithValue(amounts);
        await batch.PrepareAsync();
    }

    public async Task Upsert(Row[] rows)
    {
        if (batch != null)
        {
            for (int i = 0; i < rows.Length; i++)
                (tenants[i], codes[i], amounts[i]) = (rows[i].Tenant, rows[i].Code, rows[i].Micros);
            if (await batch.ExecuteNonQueryAsync() != rows.Length) throw new InvalidOperationException("Wrong row count");
            return;
        }
        if (buffer != null)
        {
            int written = engine == "cpp" ? Cpp.Batch(native, rows, rows.Length, buffer, buffer.Length)
                                          : Rust.Batch(native, rows, rows.Length, buffer, buffer.Length);
            if (written != rows.Length) throw new InvalidOperationException("Native batch failed");
            return;
        }
        if (managed is null)
        {
            int result = engine == "cpp" ? Cpp.Upsert(native, rows, rows.Length) : Rust.Upsert(native, rows, rows.Length);
            if (result != 0) throw new InvalidOperationException("libpq COPY failed");
            return;
        }
        var data = new System.Text.StringBuilder(rows.Length * 40);
        foreach (var row in rows)
            data.Append(row.Tenant).Append('\t').Append(row.Code).Append('\t').Append(row.Micros).Append('\n');
        using (var copy = await managed.BeginTextImportAsync("COPY stage (tenant, code, micros) FROM STDIN WITH (FORMAT text)"))
        {
            await copy.WriteAsync(data.ToString());
        }
        await Execute("INSERT INTO catalog SELECT * FROM stage ON CONFLICT (tenant, code) DO UPDATE SET micros = excluded.micros");
    }

    public async Task Validate(int count)
    {
        if (managed is null)
        {
            int result = engine == "cpp" ? Cpp.Validate(native, count) : Rust.Validate(native, count);
            if (result != 0) throw new InvalidOperationException("Invalid native database result");
            return;
        }
        await using var command = new NpgsqlCommand("SELECT count(*), count(*) FILTER (WHERE tenant <> 1 OR code < 1 OR code > @count OR micros <> code::bigint * 1234567) FROM catalog", managed);
        command.Parameters.AddWithValue("count", count);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        if (reader.GetInt64(0) != count || reader.GetInt64(1) != 0)
            throw new InvalidOperationException("Invalid managed database result");
    }

    public async Task ValidateEmpty()
    {
        if (managed is null)
        {
            int result = engine == "cpp" ? Cpp.Validate(native, 0) : Rust.Validate(native, 0);
            if (result != 0) throw new InvalidOperationException("Rollback left rows");
            return;
        }
        await using var command = new NpgsqlCommand("SELECT count(*) FROM catalog", managed);
        if ((long)(await command.ExecuteScalarAsync())! != 0) throw new InvalidOperationException("Rollback left rows");
    }

    public void Dispose()
    {
        batch?.Dispose();
        if (managed is not null) managed.Dispose();
        else if (engine == "cpp") Cpp.Close(native);
        else Rust.Close(native);
    }
}

static class Cpp
{
    [DllImport("cppnative", EntryPoint = "batch")] internal static extern int Batch(IntPtr db, [In] Row[] rows, int count, [In, Out] byte[] buffer, int size);
    [DllImport("cppnative", EntryPoint = "connect_db")] internal static extern IntPtr Connect([MarshalAs(UnmanagedType.LPUTF8Str)] string info);
    [DllImport("cppnative", EntryPoint = "close_db")] internal static extern void Close(IntPtr db);
    [DllImport("cppnative", EntryPoint = "execute")] internal static extern int Execute(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql);
    [DllImport("cppnative", EntryPoint = "upsert")] internal static extern int Upsert(IntPtr db, [In] Row[] rows, int count);
    [DllImport("cppnative", EntryPoint = "validate")] internal static extern int Validate(IntPtr db, int count);
}
static class Rust
{
    [DllImport("rustnative", EntryPoint = "batch")] internal static extern int Batch(IntPtr db, [In] Row[] rows, int count, [In, Out] byte[] buffer, int size);
    [DllImport("rustnative", EntryPoint = "connect_db")] internal static extern IntPtr Connect([MarshalAs(UnmanagedType.LPUTF8Str)] string info);
    [DllImport("rustnative", EntryPoint = "close_db")] internal static extern void Close(IntPtr db);
    [DllImport("rustnative", EntryPoint = "execute")] internal static extern int Execute(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql);
    [DllImport("rustnative", EntryPoint = "upsert")] internal static extern int Upsert(IntPtr db, [In] Row[] rows, int count);
    [DllImport("rustnative", EntryPoint = "validate")] internal static extern int Validate(IntPtr db, int count);
}

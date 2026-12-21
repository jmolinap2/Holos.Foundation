#:package Npgsql@10.0.3
using System.Diagnostics;
using Npgsql;

// Ejecutar con .NET 11 y HOLOS_BENCH_CONNECTION apuntando a PostgreSQL de laboratorio.
using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("HOLOS_BENCH_CONNECTION")
    ?? throw new InvalidOperationException("Configure HOLOS_BENCH_CONNECTION."));
connection.Open();
using var setup = new NpgsqlCommand("""
    CREATE TEMP TABLE jobs AS
    SELECT id, repeat('x', 1048576)::bytea AS content FROM generate_series(1,20) id
    """, connection);
setup.ExecuteNonQuery();

Console.WriteLine("round,full,iterations,mean_ms,allocated_bytes_per_query");
for (int round = 0; round <= 2; round++)
{
    // La primera pareja comparte conexión. Solo las tandas siguientes alternan orden.
    foreach (bool full in round == 2 ? new[] { false, true } : new[] { true, false })
    {
        int iterations = round == 0 ? 1 : 100;
        long start = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            using var command = new NpgsqlCommand(full
                ? "SELECT id, content FROM pg_temp.jobs ORDER BY id LIMIT 20"
                : "SELECT id, content IS NOT NULL AND octet_length(content)>0 FROM pg_temp.jobs ORDER BY id LIMIT 20",
                connection);
            using var reader = command.ExecuteReader();
            int available = 0;
            while (reader.Read())
                if (full ? reader.GetFieldValue<byte[]>(1).Length > 0 : reader.GetBoolean(1))
                    available++;
            if (available != 20) throw new InvalidOperationException("Conteo inesperado.");
        }
        double mean = watch.Elapsed.TotalMilliseconds / iterations;
        long allocated = (GC.GetTotalAllocatedBytes(true) - start) / iterations;
        Console.WriteLine(FormattableString.Invariant($"{round},{full},{iterations},{mean:F3},{allocated}"));
    }
}

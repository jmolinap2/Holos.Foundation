using System.Diagnostics;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

var cs = Environment.GetEnvironmentVariable("HOLOS_TEST_POSTGRES") ?? throw new Exception("Set HOLOS_TEST_POSTGRES");
if (new NpgsqlConnectionStringBuilder(cs).Host != "127.0.0.1") throw new Exception("Use loopback.");
var fork = args.Single() == "fork";
foreach (var lib in new[] {typeof(NpgsqlConnection).Assembly, typeof(NpgsqlDbContextOptionsBuilderExtensions).Assembly})
{
    var stamp = lib.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == "HolosFork");
    if (fork != (stamp != null)) throw new Exception("Wrong package");
    Console.WriteLine($"{lib.GetName().Name} {stamp?.Value ?? "official"}");
}
using var db = new DbContext(new DbContextOptionsBuilder().UseNpgsql(cs).Options);
var helper = db.GetService<ISqlGenerationHelper>();
string[] identifiers = ["enterprise", "public", "report", "select", "group", "t", "AbpUsers", "a\"b", "área", "t0"];
Console.WriteLine(string.Join(" ",identifiers.Select(helper.DelimitIdentifier)));
await using var conn = new NpgsqlConnection(cs);
await conn.OpenAsync();
await using var command = conn.CreateCommand();
foreach (var sql in new[]{"SELECT 42", "SELECT 42;SELECT 9", "SELECT 42::int", "SELECT @n", "SELECT 42", "SELECT 42 /* ; */"})
{
    command.Parameters.Clear();
    command.CommandText = sql;
    if (sql.Contains("@n")) command.Parameters.AddWithValue("n",42);
    await using var reader = await command.ExecuteReaderAsync();
    if (!await reader.ReadAsync() || reader.GetInt32(0)!=42) throw new Exception(sql);
    if (sql.EndsWith("9") && (!await reader.NextResultAsync() || !await reader.ReadAsync() || reader.GetInt32(0)!=9))
        throw new Exception("Batch");
}
var quote = new List<(double,long)>();
var query = new List<(double,long)>();
int n=0;
for (int round=-4;round<11;round++)
{
    long start=GC.GetAllocatedBytesForCurrentThread();
    var watch=Stopwatch.StartNew();
    for (int i=0;i<20000;i++)
        foreach(var name in identifiers) n+=helper.DelimitIdentifier(name).Length;
    watch.Stop();
    if(round>=0) quote.Add((watch.Elapsed.TotalMilliseconds,GC.GetAllocatedBytesForCurrentThread()-start));
    start=GC.GetTotalAllocatedBytes(true);
    watch.Restart();
    for(int i=0;i<100;i++)
    {
        await using var probe=new NpgsqlCommand("SELECT 1",conn);
        if ((int)(await probe.ExecuteScalarAsync())!=1) throw new Exception();
    }
    watch.Stop();
    if(round>=0) query.Add((watch.Elapsed.TotalMilliseconds,GC.GetTotalAllocatedBytes(true)-start));
}
Console.WriteLine($"200k identifiers {quote.Select(x=>x.Item1).Order().ElementAt(5):F3} ms {quote.Select(x=>x.Item2).Order().ElementAt(5)} B checksum={n}");
Console.WriteLine($"100 SELECT 1 {query.Select(x=>x.Item1).Order().ElementAt(5):F3} ms {query.Select(x=>x.Item2).Order().ElementAt(5)} B");

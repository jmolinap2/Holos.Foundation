using Holos.Worker;
using System.Diagnostics;

bool expectNative = args.Contains("--native");
foreach (var size in new[] { 0, 1, 127, 128, 512, 4096, 65536, 65537 })
{
    var rows = Enumerable.Range(0, size).Select(i =>
        new Attempt(i % 3 == 0 ? null : i % 7, i % 5 == 0 ? null : "á" + i % 6,
            i % 17 == 0 ? " " : "usuario" + i % 23)).ToList();
    List<Group> Original() => rows.Where(x => !string.IsNullOrWhiteSpace(x.User))
        .GroupBy(x => new { x.Id, x.Tenant, x.User })
        .Select(g => new Group(g.Key.Id, g.Key.Tenant, g.Key.User, g.Count()))
        .Where(g => g.Count >= 3).OrderByDescending(g => g.Count).ToList();
    List<Group> Current(out bool used) => BatchCounter.Count(rows, x => !string.IsNullOrWhiteSpace(x.User),
        x => (x.Id.HasValue, x.Id, x.Tenant, x.User), 3, (k, count) => new Group(k.Id, k.Tenant, k.User, count), out used);
    if (!Original().SequenceEqual(Current(out bool used)) || used != (expectNative && size is >= 128 and <= 65536))
        throw new Exception($"Mismatch at {size}, native={used}");
    if (size is not (128 or 512 or 4096)) continue;
    var rounds = 2_000_000 / size;
    for (int i = 0; i < 100; i++) { Original(); Current(out _); }
    Measure("LINQ", Original);
    Measure(used ? "C++" : "managed", () => Current(out _));

    void Measure(string mode, Func<List<Group>> run)
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        long start = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++) GC.KeepAlive(run());
        watch.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        var elapsed = process.TotalProcessorTime - cpu;
        Console.WriteLine($"{mode} rows={size} rounds={rounds} cpu_ms={elapsed.TotalMilliseconds:F1} elapsed_ms={watch.Elapsed.TotalMilliseconds:F1} managed_B_per_batch={bytes / rounds}");
    }
}
var collisions = Enumerable.Range(0, 512).Select(i => new Collision(i % 2)).ToList();
var results = BatchCounter.Count(collisions, _ => true, x => x, 1, (k, n) => (k.Id, n), out var fast);
if (fast || !results.SequenceEqual([(0, 256), (1, 256)])) throw new Exception("Collision");
Console.WriteLine("Parity OK");

record Attempt(int? Id, string Tenant, string User);
record Group(int? Id, string Tenant, string User, int Count);
record Collision(int Id)
{
    public override int GetHashCode() => 0;
}

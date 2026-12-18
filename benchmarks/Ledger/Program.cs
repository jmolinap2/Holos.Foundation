using System.Diagnostics;
using Holos.Foundation.Data.EFCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

if (args.Length != 2 || args[0] is not ("group" or "project") ||
    !int.TryParse(args[1], out var count) || count is not (10000 or 100000 or 1000000))
    throw new ArgumentException("group|project 10000|100000|1000000");

var guard = new QueryPerformanceGuard(TimeSpan.FromSeconds(1));
await using var db = new Ledger(guard);
await db.Database.OpenConnectionAsync();
await db.Database.EnsureCreatedAsync();
await db.Database.ExecuteSqlInterpolatedAsync($"""
    WITH RECURSIVE seq(x) AS (VALUES(1) UNION ALL SELECT x+1 FROM seq WHERE x < {count / 50})
    INSERT INTO Entries (Id, Company, Day, Memo) SELECT x,1,x/4,'memo' FROM seq;
    WITH RECURSIVE seq(x) AS (VALUES(1) UNION ALL SELECT x+1 FROM seq WHERE x < {count})
    INSERT INTO Lines (Id, EntryId, Account, Debit, Credit) SELECT x,1+(x-1)/50,1,x%7,x%3 FROM seq;
    INSERT INTO Entries (Id,Company,Day,Memo) VALUES (-1,2,0,'other');
    INSERT INTO Lines (Id,EntryId,Account,Debit,Credit) VALUES (-1,-1,1,9,0),(-2,1,2,9,0);
    """);

async Task<List<Row>> Read(int limit)
{
    var entries = db.Entries.AsNoTracking().Where(e => e.Company == 1 && e.Id <= limit);
    if (args[0] == "project")
    {
        var rows = await entries.SelectMany(e => e.Lines.Where(l => l.Account == 1),
                (e, l) => new { Entry = e, Line = l })
            .OrderBy(x => x.Entry.Day).ThenBy(x => x.Entry.Id).ThenBy(x => x.Line.Id)
            .Select(x => new Row(x.Entry.Id, x.Entry.Memo, x.Line.Debit, x.Line.Credit))
            .ToListAsync();
        return rows;
    }

    var headers = await entries.Where(e => e.Lines.Any(l => l.Account == 1))
        .OrderBy(e => e.Day).ThenBy(e => e.Id).Select(e => new { e.Id, e.Memo }).ToListAsync();
    var ids = headers.Select(e => e.Id).ToArray();
    var lines = await db.Entries.AsNoTracking().Where(e => ids.Contains(e.Id))
        .SelectMany(e => e.Lines).Where(l => l.Account == 1).ToListAsync();
    var byEntry = lines.GroupBy(l => l.EntryId).ToDictionary(g => g.Key, g => g.ToList());
    var result = new List<Row>();
    foreach (var header in headers)
        foreach (var line in byEntry[header.Id])
            result.Add(new Row(header.Id, header.Memo, line.Debit, line.Credit));
    return result;
}

async Task<List<Row>> Report(int limit)
{
    var rows = await Read(limit);
    decimal balance = 0;
    foreach (var row in rows) row.Balance = balance += row.Debit - row.Credit;
    return rows;
}

await Report(2);
GC.Collect();
GC.WaitForPendingFinalizers();
using var process = Process.GetCurrentProcess();
var commands = guard.Snapshot().Commands;
var collections = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
var cpu = process.TotalProcessorTime;
long startBytes = GC.GetTotalAllocatedBytes(true);
var timer = Stopwatch.StartNew();
var report = await Report(count / 50);
timer.Stop();
long allocated = GC.GetTotalAllocatedBytes(true) - startBytes;
var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
process.Refresh();
var peak = process.PeakWorkingSet64;
var gc = string.Join("/", collections.Select((n,i) => GC.CollectionCount(i) - n));
var sql = guard.Snapshot().Commands - commands;
if (report.Count != count || sql != (args[0] == "project" ? 1 : 2)) throw new Exception("Count or SQL mismatch");
decimal expected = 0;
for (int i = 1; i <= count; i++)
{
    var row = report[i-1];
    expected += i%7 - i%3;
    if (row.Id != (i-1)/50+1 || row.Memo != "memo" || row.Debit != i%7 ||
        row.Credit != i%3 || row.Balance != expected) throw new Exception($"Mismatch at {i}");
}
Console.WriteLine(FormattableString.Invariant($"{args[0]} {count} {timer.Elapsed.TotalMilliseconds:F1} {count/timer.Elapsed.TotalSeconds:F0} {cpuMs:F1} {allocated/1048576d:F2} {peak/1048576d:F1} {gc} {sql}"));

record Row(int Id, string Memo, decimal Debit, decimal Credit)
{
    public decimal Balance { get; set; }
}
class Entry
{
    public int Id { get; set; }
    public int Company { get; set; }
    public int Day { get; set; }
    public string Memo { get; set; } = "";
    public List<Line> Lines { get; set; } = [];
}
class Line
{
    public int Id { get; set; }
    public int EntryId { get; set; }
    public int Account { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
}
class Ledger(QueryPerformanceGuard guard) : DbContext
{
    public DbSet<Entry> Entries => Set<Entry>();
    public DbSet<Line> Lines => Set<Line>();
    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseSqlite("Data Source=:memory:").AddInterceptors(guard);
}

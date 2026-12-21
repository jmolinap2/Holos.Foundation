using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Holos.Foundation.Worker;

var native = args.Length > 0 && args[0] == "rust";
var timer = Stopwatch.StartNew();
var gate = new ScanGate(native);
Cycle(gate);
timer.Stop();
if (gate.Native != native) throw new InvalidOperationException("Native library unavailable");
Console.WriteLine($"native={native} first_us={timer.Elapsed.TotalMicroseconds}");
if (!gate.Request()) throw new InvalidOperationException();
Parallel.For(0, 1000, _ =>
{
    if (gate.Request()) throw new InvalidOperationException();
});
if (!gate.Complete() || gate.Complete()) throw new InvalidOperationException();
for (int i = 0; i < 500000; i++) Cycle(gate);
for (int trial = 0; trial < 5; trial++)
{
    timer.Restart();
    for (int i = 0; i < 1000000; i++) Cycle(gate);
    timer.Stop();
    Console.WriteLine(timer.Elapsed.TotalMilliseconds);
}

static void Cycle(ScanGate gate)
{
    if (!gate.Request() || gate.Request() || !gate.Complete() || gate.Complete())
        throw new InvalidOperationException();
}

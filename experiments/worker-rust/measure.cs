using System.Diagnostics;
for (int i = 0; i < 5; i++)
{
    var timer = Stopwatch.StartNew();
    using var process = Process.Start(new ProcessStartInfo(args[0], "60")
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
    })!;
    process.StandardInput.WriteLine("wake");
    await process.StandardInput.FlushAsync();
    if (await process.StandardOutput.ReadLineAsync() != "scan") throw new Exception("protocol");
    var first = timer.Elapsed.TotalMilliseconds;
    process.StandardInput.WriteLine("done");
    await process.StandardInput.FlushAsync();
    await Task.Delay(3000);
    process.Refresh();
    var rss = process.WorkingSet64;
    process.StandardInput.WriteLine("quit");
    process.StandardInput.Close();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new Exception("process failed");
    Console.WriteLine(FormattableString.Invariant($"{i},{first:F3},{rss}"));
}

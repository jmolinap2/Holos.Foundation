# PowerShell 7 on Windows, .NET 10 SDK, rustc and linker.
param([ValidateRange(1,20)][int]$Rounds = 3)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Join-Path $PSScriptRoot "obj/run-$([guid]::NewGuid())"
$engines = 'Rust','Roslyn','Mapperly'
$project = Join-Path $PSScriptRoot 'Consumer/Consumer.csproj'
dotnet build "$PSScriptRoot/Generator" -c Release -p:NuGetAudit=false -v:q
function Measure-Consumer($phase) {
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute = $false
    foreach ($arg in @('build',$project,'--no-restore','-c','Release','-m:1','-nr:false',
        '-p:UseSharedCompilation=false','-v:q') + $options) {
        $start.ArgumentList.Add($arg)
    }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $proc = [Diagnostics.Process]::Start($start)
    $peak = 0L
    while (!$proc.WaitForExit(50)) {
        $proc.Refresh()
        if ($proc.HasExited) { break }
        $memory = $proc.PrivateMemorySize64
        foreach ($child in Get-Process -Name dotnet,csc,rustc,link,mapper -ErrorAction SilentlyContinue) {
            if ($child.Id -eq $proc.Id -or $child.StartTime -lt $proc.StartTime) { continue }
            $ancestor = $child.Parent
            while ($ancestor -and $ancestor.Id -ne $proc.Id) { $ancestor = $ancestor.Parent }
            if ($ancestor) { $memory += $child.PrivateMemorySize64 }
        }
        $peak = [Math]::Max($peak, [long]$memory)
    }
    $watch.Stop()
    if ($proc.ExitCode) { throw "Build failed: $engine" }
    "$engine $phase ms=$($watch.ElapsedMilliseconds) privateMiB=$([Math]::Round($peak/1MB,1))"
}
for ($r = 0; $r -lt $Rounds; $r++) {
    for ($i = 0; $i -lt 3; $i++) {
        $engine = $engines[($i + $r) % 3]
        $dir = Join-Path $root "$r/$engine"
        $options = @("-p:Engine=$engine",'--artifacts-path',$dir,'-p:NuGetAudit=false')
        dotnet restore $project @options -v:q
        Measure-Consumer 'clean'
        Measure-Consumer 'unchanged'
        $options += '-p:AssemblyVersion=1.2.3.4'
        Measure-Consumer 'recompile'
        $values = dotnet "$dir/bin/Consumer/release/Consumer.dll"
        if ($values.Count -ne 9) { throw 'Missing measurements' }
        $sorted = $values | Sort-Object { [double]($_.Split(',')[0]) }
        "$engine runtime us,bytes=$($sorted[4])"
    }
}

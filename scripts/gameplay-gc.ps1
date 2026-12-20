#requires -Version 7.2
[CmdletBinding()]
param(
    [switch]$Satori,
    [switch]$NativeAot,
    [switch]$Unpaced,
    [switch]$Scripts,
    [ValidateRange(1, 100)][int]$Trials = 3,
    [ValidateRange(1, 1000000)][int]$Frames = 3600,
    [ValidateRange(0, 100000)][int]$Warmup = 300,
    [ValidateSet(60, 120)][int]$Hz = 60,
    [int]$Actors = 1000,
    [int]$Entities = 10000,
    [int]$Seed = 42,
    [ValidateRange(0, 4096)][int[]]$HeapMiB = @(64),
    [ValidateRange(0, 10240)][int[]]$ChurnKiB = @(0),
    [string]$Output = "artifacts\gameplay-gc\$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))"
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot
if ($Actors -lt 16 -or $Actors -gt 10000 -or $Entities -lt $Actors -or $Entities -gt 1000000 -or $Seed -lt 1) {
    throw 'Use 16..10000 actors, actors..1000000 entity slots and a positive seed.'
}
if (!$HeapMiB.Count -or !$ChurnKiB.Count -or @($HeapMiB | Select-Object -Unique).Count -ne $HeapMiB.Count -or
    @($ChurnKiB | Select-Object -Unique).Count -ne $ChurnKiB.Count) {
    throw 'Heap and churn lists must be nonempty and contain no duplicates.'
}
$out = (New-Item -ItemType Directory -Path $Output).FullName
$name = 'Aibou.Benchmarks.GameplayGc'
$project = Join-Path $root "tests\$name"
$rid = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$exe = if ($IsWindows) { "$name.exe" } else { $name }
$clr = if ($IsWindows) { 'coreclr.dll' } elseif ($IsMacOS) { 'libcoreclr.dylib' } else { 'libcoreclr.so' }
$random = [Random]::new($Seed)
$builds = @{}

function Publish-Worker([string]$variant) {
    $dir = Join-Path $out $variant
    $arguments = @('publish', $project, '-c', 'Release', '-r', $rid, '--self-contained', 'true',
        '--artifacts-path', (Join-Path $out "build-$variant"), '-o', $dir, '-warnaserror', '-v:q')
    if ($variant -eq 'satori') { $arguments += '-p:GameplaySatori=true', '-warnNotAsError:SATORI002' }
    if ($variant -eq 'aot') { $arguments += '-p:PublishAot=true' }
    & dotnet @arguments
    if ($LASTEXITCODE) { throw "Could not publish $variant." }
    $binary = Join-Path $dir $exe
    $runtime = if ($variant -eq 'aot') { $binary } else { Join-Path $dir $clr }
    $hash = (Get-FileHash $runtime).Hash
    $package = $null
    if ($variant -eq 'satori') {
        $assets = Get-Content (Join-Path $out "build-satori\obj\$name\project.assets.json") -Raw | ConvertFrom-Json -AsHashtable
        $package = @($assets.libraries.Keys | Where-Object { $_ -like "PublishWithSatoriGC.Runtime.$rid/*" })
        if ($package.Count -ne 1) { throw 'Missing or ambiguous Satori runtime pack.' }
        $package = $package[0]
        $relative = Join-Path $assets.libraries[$package].path "runtime\sharedFramework\$clr"
        $files = @($assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $relative } | Where-Object { Test-Path $_ })
        if (!$files.Count -or (Get-FileHash $files[0]).Hash -ne $hash -or $builds.stock.Hash -eq $hash) {
            throw 'Published CoreCLR does not match the selected Satori runtime pack.'
        }
    }
    $workload = if ($variant -eq 'aot') { $binary } else { Join-Path $dir "$name.dll" }
    $builds[$variant] = @{ Binary = $binary; Hash = $hash; RuntimePack = $package; WorkloadHash = (Get-FileHash $workload).Hash }
}

Publish-Worker stock
$configs = @('workstation', 'server')
if ($Satori) {
    Publish-Worker satori
    $configs += 'workstation-lowlatency', 'satori-interactive', 'satori-lowlatency'
}
if ($NativeAot) {
    Publish-Worker aot
    $configs += 'aot'
}

$commit = git -C $root rev-parse HEAD
$dirty = @(git -C $root status --short -- 'tests\Aibou.Benchmarks.GameplayGc' 'scripts\gameplay-gc.ps1' 'Directory.Build.*')
@{ Commit = $commit; ChangedSources = $dirty; Sdk = (dotnet --version); Builds = $builds; Seed = $Seed;
    StartedUtc = [DateTime]::UtcNow; Trials = $Trials; Configs = $configs; HeapMiB = $HeapMiB; ChurnKiB = $ChurnKiB
    Frames = $Frames; Warmup = $Warmup; Hz = $Hz; Actors = $Actors; Entities = $Entities; Paced = !$Unpaced; Scripts = [bool]$Scripts
} | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $out 'manifest.json')

$reference = $null
$rows = [Collections.Generic.List[object]]::new()
$order = 0
for ($trial = 1; $trial -le $Trials; $trial++) {
    $jobs = @(foreach ($heap in $HeapMiB) {
        foreach ($churn in $ChurnKiB) {
            foreach ($config in $configs) {
                foreach ($mode in 'linq', 'zlinq', 'loop') {
                    [pscustomobject]@{ Heap = $heap; Churn = $churn; Config = $config; Mode = $mode }
                }
            }
        }
    })
    for ($i = $jobs.Count - 1; $i -gt 0; $i--) {
        $j = $random.Next($i + 1)
        $jobs[$i], $jobs[$j] = $jobs[$j], $jobs[$i]
    }
    foreach ($job in $jobs) {
        $order++
        $config = $job.Config
        $variant = if ($config -like 'satori-*') { 'satori' } elseif ($config -eq 'aot') { 'aot' } else { 'stock' }
        $latency = if ($config -like '*-lowlatency') { 'lowlatency' } elseif ($config -eq 'satori-interactive') { 'interactive' } else { 'default' }
        $id = "$order-$config-$($job.Mode)-$($job.Heap)MiB-$($job.Churn)KiB"
        $path = Join-Path $out "$id.json"
        $start = [Diagnostics.ProcessStartInfo]::new($builds[$variant].Binary)
        $start.UseShellExecute = $false
        $start.RedirectStandardOutput = $true
        foreach ($key in @($start.Environment.Keys)) {
            if ($key -match '^(DOTNET|COMPlus)_(GC|ServerGC|HeapVerify|Tiered|ReadyToRun|Jit)') {
                $null = $start.Environment.Remove($key)
            }
        }
        $start.Environment['DOTNET_gcServer'] = if ($config -eq 'server') { '1' } else { '0' }
        foreach ($arg in @('--mode', $job.Mode, '--seed', $Seed, '--actors', $Actors, '--entities', $Entities,
                '--hz', $Hz, '--frames', $Frames, '--warmup', $Warmup, '--heap-mib', $job.Heap,
                '--churn-kib', $job.Churn, '--latency', $latency, '--output', $path)) {
            $start.ArgumentList.Add([string]$arg)
        }
        if ($Unpaced) { $start.ArgumentList.Add('--unpaced') }
        if ($Scripts) { $start.ArgumentList.Add('--scripts') }
        Write-Host "Trial $trial/$Trials $id"
        $child = [Diagnostics.Process]::Start($start)
        try {
            $null = $child.StandardOutput.ReadToEnd()
            $child.WaitForExit()
            if ($child.ExitCode) { throw "Worker failed: $id ($($child.ExitCode))." }
        } finally { $child.Dispose() }
        $r = Get-Content $path -Raw | ConvertFrom-Json
        if ($variant -eq 'stock' -and $r.ServerGC -ne ($config -eq 'server')) { throw "Wrong GC: $id" }
        if ($r.DynamicCode -ne ($variant -ne 'aot')) { throw "Unexpected dynamic code support: $id" }
        $fingerprint = "$($r.StateHash):$($r.TickDigest)"
        if ($null -eq $reference) { $reference = $fingerprint }
        if ($fingerprint -ne $reference) { throw "Simulation mismatch: $id" }
        $m = $r.Metrics
        $row = [pscustomobject]@{
            Trial = $trial; Order = $order; Config = $config; Mode = $job.Mode; HeapMiB = $job.Heap
            ServerGC = $r.ServerGC; Latency = $r.Latency
            ChurnKiB = $job.Churn; Missed = $m.MissedDeadlines; Longest = $m.LongestMissStreak; Seconds = $m.ElapsedSeconds
            P99WorkMs = $m.WorkMs.P99; P999WorkMs = $m.WorkMs.P999; WorstWorkMs = $m.WorkMs.Worst
            P999CompletionMs = if (!$Unpaced) { $m.ScheduledCompletionMs.P999 }
            RaidBytesPerTick = $m.RaidBytesPerTick; ScriptBytesPerTick = $m.ScriptBytesPerTick
            PressureBytesPerTick = $m.PressureBytesPerTick; ProcessBytes = $r.ProcessAllocatedBytes
            CpuSeconds = $r.CpuSeconds; PeakRssBytes = $r.ProcessPeakRssBytes; PauseMs = $r.PauseMs
            StateHash = $r.StateHash; Report = "$id.json"
        }
        $row | Export-Csv (Join-Path $out 'trials.csv') -Append
        $rows.Add($row)
    }
}
function Median([double[]]$values) {
    [Array]::Sort($values)
    $mid = $values.Length -shr 1
    if ($values.Length % 2) { return $values[$mid] }
    return ($values[$mid - 1] + $values[$mid]) / 2
}

$rows | Group-Object Config, Mode, HeapMiB, ChurnKiB | ForEach-Object {
    $g = $_.Group
    if ($g.Count -ne $Trials) { throw "Incomplete group: $($_.Name)" }
    [pscustomobject]@{
        Config = $g[0].Config; Mode = $g[0].Mode; HeapMiB = $g[0].HeapMiB; ChurnKiB = $g[0].ChurnKiB
        Trials = $Trials; Ticks = $Trials * $Frames
        Misses = if (!$Unpaced) { ($g.Missed | Measure-Object -Sum).Sum }
        MaxStreak = if (!$Unpaced) { ($g.Longest | Measure-Object -Maximum).Maximum }
        MedianP999CompletionMs = if (!$Unpaced) { Median $g.P999CompletionMs }
        MinP999WorkMs = ($g.P999WorkMs | Measure-Object -Minimum).Minimum
        MedianP999WorkMs = Median $g.P999WorkMs
        MaxP999WorkMs = ($g.P999WorkMs | Measure-Object -Maximum).Maximum
        WorstWorkMs = ($g.WorstWorkMs | Measure-Object -Maximum).Maximum
        MedianRaidBytesPerTick = Median $g.RaidBytesPerTick
        MedianScriptBytesPerTick = Median $g.ScriptBytesPerTick
        MedianPressureBytesPerTick = Median $g.PressureBytesPerTick
        MedianCpuSeconds = Median $g.CpuSeconds
        MaxPeakRssBytes = ($g.PeakRssBytes | Measure-Object -Maximum).Maximum
    }
} | Export-Csv (Join-Path $out 'summary.csv')
Write-Host "Completed $order isolated trials: $out"

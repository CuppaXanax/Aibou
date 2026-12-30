param(
    [string]$CsharpcExe = 'D:\oss\tools\llvm-mingw\release\csharpc-0.2.0-alpha-win-arm64\csharpc.exe'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = $PSScriptRoot
$resultsPath = Join-Path $root 'RESULTS.md'
$csproj = Join-Path $root 'csharp-aibou\MusicalChairs.Aibou.csproj'
$csOutput = Join-Path $root 'csharp-aibou\bin\Release\net11.0'
$aotOutput = Join-Path $csOutput 'win-arm64\publish\MusicalChairs.Aibou.exe'
$dodManifest = Join-Path $root 'rust-dod\Cargo.toml'
$bevyManifest = Join-Path $root 'rust-bevy\Cargo.toml'
$dodExe = Join-Path $root 'rust-dod\target\release\musical-chairs-rust-dod.exe'
$bevyExe = Join-Path $root 'rust-bevy\target\release\musical-chairs-rust-bevy.exe'
$script:Invariant = [Globalization.CultureInfo]::InvariantCulture

function Invoke-Checked {
    param([string]$File, [string[]]$Arguments)
    Write-Host ('> ' + $File + ' ' + ($Arguments -join ' '))
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code $LASTEXITCODE`: $File"
    }
}

function Invoke-Captured {
    param([string]$File, [string[]]$Arguments)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $output = @(& $File @Arguments 2>&1)
    $exitCode = $LASTEXITCODE
    $watch.Stop()
    if ($exitCode -ne 0) {
        $details = $output -join [Environment]::NewLine
        throw "Process failed with exit code $exitCode`: $File`n$details"
    }
    [pscustomobject]@{ Output = $output; ElapsedMs = $watch.Elapsed.TotalMilliseconds }
}

function Get-Results {
    param([string]$Name, [object[]]$Output)
    $rows = [Collections.Generic.List[object]]::new()
    foreach ($entry in $Output) {
        $line = [string]$entry
        if (-not $line.StartsWith('RESULT|', [StringComparison]::Ordinal)) {
            continue
        }
        $parts = $line.Split('|')
        if ($parts.Length -ne 9) {
            throw "Malformed result row from $Name`: $line"
        }
        $rows.Add([pscustomobject]@{
            Name = $Name
            Version = [int]$parts[1]
            P50 = [double]::Parse($parts[2], $script:Invariant)
            P99 = [double]::Parse($parts[3], $script:Invariant)
            Tps = [double]::Parse($parts[4], $script:Invariant)
            Alloc = [double]::Parse($parts[5], $script:Invariant)
            Checksum = $parts[6].ToUpperInvariant()
            Replay = $parts[7].ToUpperInvariant()
            Rss = [double]::Parse($parts[8], $script:Invariant)
        })
        Write-Host $line
    }
    if ($rows.Count -ne 8) {
        throw "$Name produced $($rows.Count) revisions; expected 8."
    }
    return ,$rows.ToArray()
}

function Invoke-Contender {
    param(
        [string]$Name,
        [string]$File,
        [string[]]$PrefixArguments,
        [string]$BinaryPath,
        [int]$Threads
    )
    Assert-ACPower
    Write-Host "`n=== $Name (--threads $Threads) ==="
    $threadArguments = @('--threads', [string]$Threads)
    $startup = Invoke-Captured $File (@($PrefixArguments) + $threadArguments + @('--startup-probe'))
    if (($startup.Output -join "`n") -notmatch 'STARTUP_OK') {
        throw "$Name startup probe failed."
    }
    Assert-ACPower
    $full = Invoke-Captured $File (@($PrefixArguments) + $threadArguments)
    Assert-ACPower
    $rows = Get-Results $Name $full.Output
    $binary = Get-Item $BinaryPath
    [pscustomobject]@{
        Name = $Name
        Rows = $rows
        StartupMs = $startup.ElapsedMs
        BinaryBytes = $binary.Length
        Loc = 0
    }
}

function Get-Loc {
    param([string[]]$Paths)
    $count = 0
    foreach ($path in $Paths) {
        foreach ($line in [IO.File]::ReadAllLines($path)) {
            $text = $line.Trim()
            if ($text.Length -gt 0 -and
                -not $text.StartsWith('//') -and
                -not $text.StartsWith('/*') -and
                -not $text.StartsWith('*') -and
                -not $text.StartsWith('#!')) {
                $count++
            }
        }
    }
    return $count
}

function Compile-Csharpc {
    param([string]$Compiler)
    if (-not (Test-Path -LiteralPath $Compiler -PathType Leaf)) {
        throw "C# compiler not found: $Compiler"
    }
    $outputDirectory = Join-Path $root 'csharpc\bin'
    New-Item -ItemType Directory -Force $outputDirectory | Out-Null
    $llvmBin = 'D:\oss\tools\llvm-mingw\llvm-mingw-20250709-ucrt-aarch64\bin'
    if (-not (Test-Path (Join-Path $llvmBin 'clang.exe'))) {
        throw "LLVM-MinGW clang.exe not found under $llvmBin"
    }
    $env:PATH = "$llvmBin;$env:PATH"
    $env:CSHARPC_CC = Join-Path $llvmBin 'clang.exe'

    $aibouDll = Join-Path $csOutput 'MusicalChairs.Aibou.dll'
    $aibouOutput = Join-Path $outputDirectory 'MusicalChairs.Aibou.Native.exe'
    $aibouLogs = @(& $Compiler $aibouDll '-O2' '-o' $aibouOutput 2>&1)
    $aibouExitCode = $LASTEXITCODE
    $aibouStatus = 'Compiled actual MusicalChairs.Aibou.dll with csharpc -O2.'
    $aibouWarnings = @($aibouLogs | Where-Object { [string]$_ -match 'warning CS' })
    if ($aibouExitCode -eq 0 -and $aibouWarnings.Count -gt 0) {
        $aibouStatus += ' ' + (($aibouWarnings | ForEach-Object { [string]$_ }) -join ' ')
    }
    if ($aibouExitCode -ne 0) {
        $llvmDiagnostics = @($aibouLogs | Where-Object { [string]$_ -match 'CSLLVM0001' })
        if ($llvmDiagnostics.Count -gt 0) {
            Write-Host 'Aibou csharpc LLVM diagnostics:'
            $llvmDiagnostics | ForEach-Object { Write-Host ([string]$_) }
        }
        $compilerDiagnostics = @($aibouLogs | Where-Object { [string]$_ -match 'error CS|csharpc: error' })
        $aibouStatus = "FAILED (exit $aibouExitCode): " + (($compilerDiagnostics | ForEach-Object { [string]$_ }) -join ' ')
        if ($compilerDiagnostics.Count -eq 0) {
            $aibouStatus = "FAILED (exit $aibouExitCode): " + (($aibouLogs | ForEach-Object { [string]$_ }) -join ' ')
        }
        Write-Host "Aibou csharpc status: $aibouStatus"
    }

    $rawOutput = Join-Path $outputDirectory 'MusicalChairs.RawCsharp.exe'
    $sourceFiles = @(
        (Join-Path $root 'csharpc\Program.cs'),
        (Join-Path $root 'csharp-aibou\Simulation.cs')
    )
    Invoke-Checked $Compiler ($sourceFiles + @('-O2', '-o', $rawOutput)) | Out-Null
    return [pscustomobject]@{ Aibou = $(if ($aibouExitCode -eq 0) { $aibouOutput } else { $null }); Raw = $rawOutput; AibouStatus = $aibouStatus }
}

function Get-BinaryMegabytes {
    param([long]$Bytes)
    return $Bytes / 1MB
}

function Assert-ACPower {
    $status = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus -ErrorAction SilentlyContinue)
    if ($status.Count -eq 0 -or @($status | Where-Object { $_.PowerOnline -eq $true }).Count -eq 0) {
        throw 'AC power is not verified (Windows BatteryStatus.PowerOnline is not true); refusing to report benchmark timings.'
    }
}

Assert-ACPower
$powerNote = 'Windows BatteryStatus.PowerOnline=True'

$env:DOTNET_TieredCompilation = '1'
$env:DOTNET_TieredPGO = '1'

Write-Host 'Building contenders serially...'
Invoke-Checked 'dotnet' @('build', $csproj, '-c', 'Release')

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$installation = if (Test-Path $vswhere) {
    (& $vswhere -latest -products '*' -property installationPath | Select-Object -First 1)
}
if ($installation) {
    $msvcRoots = Get-ChildItem (Join-Path $installation 'VC\Tools\MSVC') -Directory -ErrorAction SilentlyContinue
    $msvcRoot = $msvcRoots | Sort-Object Name -Descending | Select-Object -First 1
    $hostArch = if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq [Runtime.InteropServices.Architecture]::Arm64) { 'Hostarm64' } else { 'Hostx64' }
    $linkDirectory = Join-Path $msvcRoot.FullName "bin\$hostArch\arm64"
    if (Test-Path (Join-Path $linkDirectory 'link.exe')) {
        $env:PATH = "$linkDirectory;$env:PATH"
        $sdkLibRoot = 'C:\Program Files (x86)\Windows Kits\10\Lib'
        $sdkVersion = Get-ChildItem $sdkLibRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        if ($null -ne $sdkVersion) {
            $libPaths = @(
                (Join-Path $msvcRoot.FullName 'lib\arm64'),
                (Join-Path $sdkVersion.FullName 'ucrt\arm64'),
                (Join-Path $sdkVersion.FullName 'um\arm64')
            )
            $env:LIB = ($libPaths -join ';') + ';' + $env:LIB
        }
    }
}
Invoke-Checked 'dotnet' @('publish', $csproj, '-c', 'Release', '-r', 'win-arm64', '-p:PublishAot=true')
Invoke-Checked 'cargo' @('build', '--release', '--manifest-path', $dodManifest)
Invoke-Checked 'cargo' @('build', '--release', '--manifest-path', $bevyManifest)

$compiledCsharpc = Compile-Csharpc $CsharpcExe
$definitions = [Collections.Generic.List[object]]::new()
$coreDll = Join-Path $csOutput 'MusicalChairs.Aibou.dll'
$definitions.Add([pscustomobject]@{ Name = 'Aibou CoreCLR'; File = 'dotnet'; Prefix = @($coreDll); Binary = $coreDll })
$definitions.Add([pscustomobject]@{ Name = 'Aibou NativeAOT'; File = $aotOutput; Prefix = @(); Binary = $aotOutput })
if ($null -ne $compiledCsharpc.Aibou) {
    $definitions.Add([pscustomobject]@{ Name = 'Aibou csharpc (LLVM 20)'; File = $compiledCsharpc.Aibou; Prefix = @(); Binary = $compiledCsharpc.Aibou })
}
$definitions.Add([pscustomobject]@{ Name = 'Raw C# csharpc (LLVM 20)'; File = $compiledCsharpc.Raw; Prefix = @(); Binary = $compiledCsharpc.Raw })
$definitions.Add([pscustomobject]@{ Name = 'Rust DOD'; File = $dodExe; Prefix = @(); Binary = $dodExe })
$definitions.Add([pscustomobject]@{ Name = 'Rust Bevy ECS'; File = $bevyExe; Prefix = @(); Binary = $bevyExe })

$locs = @{
    'Aibou CoreCLR' = Get-Loc @((Join-Path $root 'csharp-aibou\Program.cs'), (Join-Path $root 'csharp-aibou\Simulation.cs'))
    'Aibou NativeAOT' = Get-Loc @((Join-Path $root 'csharp-aibou\Program.cs'), (Join-Path $root 'csharp-aibou\Simulation.cs'))
    'Aibou csharpc (LLVM 20)' = Get-Loc @((Join-Path $root 'csharp-aibou\Program.cs'), (Join-Path $root 'csharp-aibou\Simulation.cs'))
    'Raw C# csharpc (LLVM 20)' = Get-Loc @((Join-Path $root 'csharpc\Program.cs'), (Join-Path $root 'csharp-aibou\Simulation.cs'))
    'Rust DOD' = Get-Loc @((Join-Path $root 'rust-dod\src\main.rs'))
    'Rust Bevy ECS' = Get-Loc @((Join-Path $root 'rust-bevy\src\main.rs'), (Join-Path $root 'rust-dod\src\main.rs'))
}
$threadRuns = @{}
foreach ($threads in @(1, 8)) {
    $rowsForThreads = [Collections.Generic.List[object]]::new()
    foreach ($definition in $definitions) {
        $contender = Invoke-Contender $definition.Name $definition.File $definition.Prefix $definition.Binary $threads
        $contender.Loc = $locs[$contender.Name]
        $rowsForThreads.Add($contender)
    }
    $threadRuns[$threads] = $rowsForThreads.ToArray()
}

$expectedDigests = @(
    '5DDF00057C6E9F02', '1FC34DFD737DB437', '96F9C69BB9B8F8E1', '558384E9CD2B27EE',
    'DEF04F4692893444', 'FB8045512357077B', 'D68DC125CB29FE02', '1AE6DDAA3C17871D'
)
foreach ($threads in @(1, 8)) {
    foreach ($version in 1..8) {
        $digests = @($threadRuns[$threads] | ForEach-Object {
            ($_.Rows | Where-Object Version -eq $version).Checksum
        } | Select-Object -Unique)
        if ($digests.Count -ne 1 -or $digests[0] -ne $expectedDigests[$version - 1]) {
            throw "V$version digest mismatch at $threads thread(s): $($digests -join ', ')"
        }
    }
    $replays = @($threadRuns[$threads] | ForEach-Object {
        ($_.Rows | Where-Object Version -eq 8).Replay
    } | Select-Object -Unique)
    if ($replays.Count -ne 1 -or $replays[0] -ne $expectedDigests[7]) {
        throw "V8 rollback replay digest mismatch at $threads thread(s): $($replays -join ', ')"
    }
}
for ($version = 1; $version -le 8; $version++) {
    $single = @($threadRuns[1] | ForEach-Object { ($_.Rows | Where-Object Version -eq $version).Checksum } | Select-Object -Unique)
    $multi = @($threadRuns[8] | ForEach-Object { ($_.Rows | Where-Object Version -eq $version).Checksum } | Select-Object -Unique)
    if ($single.Count -ne 1 -or $multi.Count -ne 1 -or $single[0] -ne $multi[0]) {
        throw "V$version cross-thread digest mismatch: 1-thread=$($single -join ', ') 8-thread=$($multi -join ', ')"
    }
}

$scoreRows = @{}
foreach ($threads in @(1, 8)) {
    $rows = [Collections.Generic.List[string]]::new()
    $rows.Add('| Contender | p50 tick (ms) | p99 tick (ms) | Throughput (ticks/s) | Peak RSS (MB) | Managed alloc/tick (B) | Binary (MB) | Cold startup (ms) | Gameplay LOC | V8 digest |')
    $rows.Add('|---|---:|---:|---:|---:|---:|---:|---:|---:|---|')
    foreach ($contender in $threadRuns[$threads]) {
        $v8 = $contender.Rows | Where-Object Version -eq 8
        $alloc = if ($contender.Name -like 'Aibou*' -or $contender.Name -like 'Raw C# csharpc*') {
            $v8.Alloc.ToString('F2', $script:Invariant)
        } else { 'n/a' }
        $rows.Add(('| {0} | {1:F3} | {2:F3} | {3:F2} | {4:F2} | {5} | {6:F2} | {7:F2} | {8} | `{9}` |' -f
            $contender.Name, $v8.P50, $v8.P99, $v8.Tps, $v8.Rss, $alloc,
            (Get-BinaryMegabytes $contender.BinaryBytes), $contender.StartupMs, $contender.Loc, $v8.Checksum))
    }
    if ($null -eq $compiledCsharpc.Aibou) {
        $rows.Add("| Aibou csharpc (LLVM 20) | BLOCKED | BLOCKED | BLOCKED | BLOCKED | n/a | n/a | n/a | $($locs['Aibou csharpc (LLVM 20)']) | n/a |")
    }
    $scoreRows[$threads] = $rows.ToArray()
}

$digestRows = [Collections.Generic.List[string]]::new()
$digestRows.Add('| Revision | 1-thread FNV-1a | 8-thread FNV-1a |')
$digestRows.Add('|---:|---|---|')
for ($version = 1; $version -le 8; $version++) {
    $digestRows.Add("| V$version | ``$($expectedDigests[$version - 1])`` | ``$($expectedDigests[$version - 1])`` |")
}

$document = @(
    '# Hawthorne Memorial Institute for Applied Musical Chairs'
    ''
    "> Generated $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz') on Windows ARM64. Power: $powerNote. Each thread-count batch ran serially."
    ''
    'Workload: 100,000 participants, 100,000 chairs, SplitMix64 seed `0x484D494D43483101`, 20 warmup ticks and 120 measured ticks/revision. Timings include a per-tick FNV-1a digest. See [SPEC.md](SPEC.md) for rules and this script for the run procedure.'
    ''
    'Contenders: Aibou CoreCLR, Aibou NativeAOT, Aibou csharpc (LLVM 20), Raw C# csharpc (LLVM 20), Rust DOD, and Rust Bevy ECS.'
    ''
    '## Single-thread scorecard (`--threads 1`)'
    ''
    'Each row reports V8 (the full V1–V8 workload). p50/p99 are per measured tick; cold startup is a separate process probe.'
    ''
    $scoreRows[1]
    ''
    '## Multi-core scorecard (`--threads 8`)'
    ''
    $scoreRows[8]
    ''
    '## Digest parity'
    ''
    'Every V1–V8 digest is checked against the canonical values and across all contenders at both thread counts. V8 rollback/replay must also match.'
    ''
    $digestRows
    ''
    "Aibou csharpc status: $($compiledCsharpc.AibouStatus)"
    ''
    'Aibou CoreCLR used Release with `DOTNET_TieredPGO=1`; NativeAOT used `dotnet publish -c Release -r win-arm64 -p:PublishAot=true`. `Aibou csharpc` compiles the actual project-built `MusicalChairs.Aibou.dll` (including Aibou.Core and Aibou.World) with `-O2`; the raw C# row compiles its separate source control.'
    ''
    'Rust builds used `--release`; DOD uses Rayon range passes and Bevy uses a configured multi-thread task pool plus parallel ECS component application. Lines of gameplay code exclude blank/comment-only lines. Binary size is the main executable/module.'
) -join [Environment]::NewLine
[IO.File]::WriteAllText($resultsPath, $document, [Text.UTF8Encoding]::new($false))
Write-Host "`nWrote $resultsPath"
Get-Content $resultsPath

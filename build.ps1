#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Position = 0, ValueFromRemainingArguments = $true)]
    [string[]]$Stages = @(),
    [switch]$List,
    [string]$Base,
    [ValidateSet('inner', 'outer', 'ci')]
    [string]$Loop = 'inner',
    [switch]$NoBuild,
    [switch]$Ci
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

# The single source of truth for what the framework workflow runs.
$ciStages = @('bridges', 'build', 'format', 'test', 'api', 'aot', 'packages', 'demos', 'rehearse')

$stageTable = [ordered]@{
    bridges = 'Install and compile browser bridges; run browser contract checks.'
    build = 'Build the Release solution with warnings as errors.'
    format = 'Verify changed C# formatting against a base ref.'
    test = 'Run inner, outer, or full CI test suites.'
    api = 'Verify released package API compatibility.'
    aot = 'Publish and run the four AOT consumer smoke checks for this host.'
    packages = 'Pack, generate, restore, publish, and smoke-test framework packages.'
    demos = 'Compile shader authoring in demos and the web sample.'
    stress = 'Repeat resource, streaming, replay, and loopback scenarios.'
    perf = 'Run performance floors, contracts, worker, and upload-query checks.'
    rehearse = 'Run the Bellhop, Playground, and Lamplighters Windows rehearsals.'
    'linux-build' = 'Build Vulkan, Linux platform, and Linux audio projects.'
    'linux-test' = 'Run Linux unit and architecture guardrails.'
    'linux-rehearse' = 'Run the Bellhop Linux rehearsal.'
    'linux-publish' = 'Cross-publish Bellhop for linux-arm64.'
    precommit = 'Check staged C# formatting and whitespace without running tests.'
    ci = "Run the Windows framework CI sequence: $($ciStages -join ', ') (tests use -Loop ci)."
}

if ($List) {
    foreach ($name in $stageTable.Keys) {
        '{0,-16} {1}' -f $name, $stageTable[$name]
    }
    return
}

if (!$Stages.Count) {
    throw 'Usage: ./build.ps1 <stage>... [-Loop inner|outer|ci] [-Base <ref>] [-NoBuild] [-Ci], or ./build.ps1 -List'
}

$expandedStages = [System.Collections.Generic.List[string]]::new()
foreach ($stage in $Stages) {
    if ($stage -eq 'ci') {
        $expandedStages.AddRange([string[]]$ciStages)
        if (!$PSBoundParameters.ContainsKey('Loop')) { $Loop = 'ci' }
    } else {
        $expandedStages.Add($stage)
    }
}
foreach ($stage in $expandedStages) {
    if (!$stageTable.Contains($stage) -or $stage -eq 'ci') {
        throw "Unknown stage '$stage'. Run ./build.ps1 -List to see available stages."
    }
}

function Invoke-Native([string]$Command, [string[]]$Arguments, [string]$WorkingDirectory = $root) {
    Push-Location $WorkingDirectory
    try {
        & $Command @Arguments
        $code = $LASTEXITCODE
    } finally {
        Pop-Location
    }
    if ($code -ne 0) {
        throw "$Command failed (exit code $code)."
    }
}

function Assert-Tool([string]$Name, [string]$InstallHint) {
    if (!(Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "Required tool '$Name' was not found on PATH. $InstallHint"
    }
}

function Get-HostRid {
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    $arch = switch ($architecture) {
        X64 { 'x64' }
        Arm64 { 'arm64' }
        default { throw "Unsupported host architecture '$architecture' for Native AOT." }
    }
    if ($IsWindows) { return "win-$arch" }
    if ($IsLinux) { return "linux-$arch" }
    throw 'Native AOT stages support Windows and Linux hosts only.'
}

function Get-ChangedCsFiles([string]$DiffBase, [switch]$Staged) {
    if ($Staged) {
        $files = @(git diff --cached --name-only --diff-filter=ACMR -- '*.cs')
    } else {
        if (!$DiffBase) {
            $DiffBase = git merge-base origin/main HEAD
            if ($LASTEXITCODE -or !$DiffBase) {
                throw 'Cannot find merge-base with origin/main; fetch it or pass -Base <ref>.'
            }
        }
        $files = @(git diff --name-only --diff-filter=ACMR "$DiffBase...HEAD" -- '*.cs')
    }
    if ($LASTEXITCODE) {
        throw 'Cannot compute changed C# files.'
    }
    return @($files | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
}

function Invoke-FormatFiles([string[]]$Files) {
    for ($i = 0; $i -lt $Files.Count; $i += 180) {
        $last = [Math]::Min($i + 179, $Files.Count - 1)
        $batch = @($Files[$i..$last])
        $arguments = @('format', 'whitespace', '.', '--folder', '--verify-no-changes', '--include') + $batch
        Invoke-Native 'dotnet' $arguments
    }
}

function Use-LocalNode {
    if (Get-Command npm -ErrorAction SilentlyContinue) { return }
    $bootstrap = Join-Path $root '.node-bootstrap'
    $candidate = Get-ChildItem $bootstrap -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.FullName 'node_modules/npm/bin/npm-cli.js') } |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($candidate) {
        $env:PATH = "$($candidate.FullName)$([IO.Path]::PathSeparator)$env:PATH"
    }
}

function Invoke-Bridges {
    Use-LocalNode
    Assert-Tool 'node' 'Install Node.js 24, or unpack an official Node.js distribution under .node-bootstrap/.'
    Assert-Tool 'npm' 'Install Node.js 24 (npm ships with it), or unpack an official Node.js distribution under .node-bootstrap/.'
    $tsc = Join-Path $root 'node_modules\typescript\bin\tsc'
    $webgpuTypes = Join-Path $root 'node_modules\@webgpu\types\dist\index.d.ts'
    if ($Ci -or !(Test-Path $tsc) -or !(Test-Path $webgpuTypes)) {
        Invoke-Native 'npm' @('ci')
    }
    Invoke-Native 'npm' @('run', 'build:ts')
    Invoke-Native 'node' @('--test', 'tests\_browser\platform.test.mjs', 'tests\_browser\bindings.test.mjs')
    Invoke-Native 'git' @('diff', '--exit-code', '--', 'src')
}

function Invoke-Build {
    Invoke-Native 'dotnet' @('build', 'Aibou.slnx', '-c', 'Release', '-warnaserror')
}

function Invoke-Format {
    Invoke-FormatFiles (Get-ChangedCsFiles $Base)
}

function Invoke-Test {
    if ($IsWindows -and !(Get-Command dxc -ErrorAction SilentlyContinue) -and !$env:VULKAN_SDK) {
        throw 'Shader tests need dxc. Add the Windows SDK bin\<version>\x64 directory (or a Vulkan SDK) to PATH.'
    }
    if ($Loop -ne 'inner') {
        Assert-Tool 'ffmpeg' 'Install FFmpeg (CI uses choco install ffmpeg --yes --no-progress).'
        Assert-Tool 'ffprobe' 'Install FFmpeg (CI uses choco install ffmpeg --yes --no-progress).'
    }
    $noBuild = $NoBuild -or $expandedStages.Contains('build')
    if ($Loop -eq 'ci') {
        $testArgs = @('test', 'Aibou.slnx', '-c', 'Release')
        if ($noBuild) { $testArgs += '--no-build' }
        $testArgs += @('-m:1', '--blame-hang-timeout', '5m', '--logger', 'trx')
        Invoke-Native 'dotnet' $testArgs
        return
    }
    $projects = if ($Loop -eq 'inner') {
        @('tests\Aibou.UnitTests\Aibou.UnitTests.csproj', 'tests\Aibou.GameApplication.Tests\Aibou.GameApplication.Tests.csproj')
    } else {
        @('tests\Aibou.UnitTests\Aibou.UnitTests.csproj', 'tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj',
            'tests\Aibou.GameApplication.Tests\Aibou.GameApplication.Tests.csproj')
    }
    foreach ($project in $projects) {
        $testArgs = @('test', $project, '-c', 'Release', '-m:1')
        if ($Loop -eq 'inner') {
            $testArgs += @('--filter', 'Category!=Gpu&Category!=Media&Category!=Network&Category!=Slow')
        }
        if ($noBuild) { $testArgs += '--no-build' }
        Invoke-Native 'dotnet' $testArgs
    }
}

function Invoke-Api {
    Invoke-Native 'pwsh' @('-NoProfile', '-File', (Join-Path $root 'scripts/verify-package-api.ps1'))
}

function Invoke-Aot {
    $rid = Get-HostRid
    $exe = if ($IsWindows) { '.exe' } else { '' }
    $smokes = @(
        @{ Project = 'samples\Aibou.Samples.GameApplication'; Output = 'artifacts\aot'; Name = "Aibou.Samples.GameApplication$exe"; Arguments = @('--aibou-run', 'verify', '--aibou-software'); Aot = $true; Failure = 'Native AOT game verification failed' },
        @{ Project = 'samples\Aibou.Samples.Pencil'; Output = 'artifacts\aot-pencil'; Name = "Aibou.Samples.Pencil$exe"; Arguments = @('artifacts\pencil'); Aot = $true; Failure = 'Native AOT pencil replay failed' },
        @{ Project = 'tests\Aibou.ComponentModel.AotSmoke'; Output = 'artifacts\aot-components'; Name = "Aibou.ComponentModel.AotSmoke$exe"; Arguments = @(); Aot = $false; Failure = 'Generated codec smoke failed' },
        @{ Project = 'samples\Aibou.Samples.Hosting'; Output = 'artifacts\aot-hosting'; Name = "Aibou.Samples.Hosting$exe"; Arguments = @('--Aibou:Name=FrameworkSmoke'); Aot = $true; Failure = 'Native host did not run a frame with the command-line configuration' }
    )
    foreach ($smoke in $smokes) {
        $publish = @('publish', $smoke.Project, '-c', 'Release', '-r', $rid, '-o', $smoke.Output)
        if ($smoke.Aot) { $publish += '-p:PublishAot=true' }
        Invoke-Native 'dotnet' $publish
        if ($smoke.Project -eq 'samples\Aibou.Samples.Hosting') {
            $executable = Join-Path (Join-Path $root $smoke.Output) $smoke.Name
            $runArguments = [string[]]$smoke.Arguments
            $output = & $executable @runArguments
            $code = $LASTEXITCODE
            $output | Write-Host
            if ($code -or !($output -match '^FrameworkSmoke: frame [1-9]\d*$')) { throw $smoke.Failure }
        } else {
            $executable = Join-Path (Join-Path $root $smoke.Output) $smoke.Name
            Invoke-Native $executable $smoke.Arguments
        }
    }
}

function Invoke-Packages {
    Invoke-Native 'dotnet' @('msbuild', 'tools\Aibou.Packages.proj', '-t:PackAll')
    $template = Get-ChildItem 'artifacts\packages\Aibou.Templates.*.nupkg' | Select-Object -First 1
    if (!$template) { throw 'Aibou.Templates package was not packed.' }
    $tempRoot = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
    $game = Join-Path $tempRoot 'FrameworkSmoke'
    # A private template hive and package cache keep reruns repeatable and
    # stop a stale Aibou 0.1.0 in the user's caches from masking this pack.
    $hive = Join-Path $tempRoot 'FrameworkSmoke.hive'
    $packages = Join-Path $tempRoot 'FrameworkSmoke.nuget'
    foreach ($path in @($game, $hive)) {
        if (Test-Path $path) { Remove-Item $path -Recurse -Force }
    }
    Get-ChildItem $packages -Directory -Filter 'aibou.*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    Invoke-Native 'dotnet' @('new', 'install', $template.FullName, '--debug:custom-hive', $hive)
    Invoke-Native 'dotnet' @('new', 'aibou-jam', '--name', 'FrameworkSmoke', '--output', $game, '--debug:custom-hive', $hive)
    $feed = [IO.Path]::GetFullPath((Join-Path $root 'artifacts\packages'))
    $escapedFeed = [System.Security.SecurityElement]::Escape($feed)
    # CI pins nuget.org; local runs keep the machine's configured feeds.
    $upstream = if ($Ci) { "    <clear />`n    <add key=`"nuget.org`" value=`"https://api.nuget.org/v3/index.json`" protocolVersion=`"3`" />`n" } else { '' }
    $config = @"
<configuration>
  <packageSources>
$upstream    <add key="aibou-packages" value="$escapedFeed" />
  </packageSources>
</configuration>
"@
    Set-Content (Join-Path $game 'NuGet.Config') $config -Encoding utf8NoBOM
    Invoke-Native 'dotnet' @('publish', 'tests\Aibou.Production.Browser', '-c', 'Release', '-warnaserror', '-o', 'artifacts\vp-browser')
    $previousPackages = $env:NUGET_PACKAGES
    $env:NUGET_PACKAGES = $packages
    # The CLI's tool resolver cache maps aibou.tool 0.1.0 to whichever package
    # folder restored it first, so a fixed version would otherwise skip this pack.
    $cliHome = if ($env:DOTNET_CLI_HOME) { $env:DOTNET_CLI_HOME } else { [Environment]::GetFolderPath('UserProfile') }
    Get-ChildItem (Join-Path $cliHome '.dotnet\toolResolverCache') -Recurse -File -Filter 'aibou.tool' -ErrorAction SilentlyContinue | Remove-Item -Force
    try {
        Invoke-Native 'dotnet' @('tool', 'restore') $game
        Invoke-Native 'dotnet' @('tool', 'run', 'aibou', '--', 'publish', '--project', 'Windows\FrameworkSmoke.csproj', '--rid', 'win-x64', '--expect-pixel', '6495EDFF') $game
        $workloads = Invoke-NativeCapture 'dotnet' @('workload', 'list')
        if ($workloads -notmatch '(?m)\bwasm-tools\b') {
            Invoke-Native 'dotnet' @('workload', 'install', 'wasm-tools')
        }
        Invoke-Native 'dotnet' @('tool', 'run', 'aibou', '--', 'publish', '--project', 'Web\Web.csproj', '--rid', 'browser-wasm') $game
        Invoke-Native 'dotnet' @('tool', 'run', 'aibou', '--', 'browser', 'smoke', (Join-Path $root 'artifacts\vp-browser\wwwroot'), '--mode', 'production') $game
    } finally {
        $env:NUGET_PACKAGES = $previousPackages
    }
}
function Invoke-NativeCapture([string]$Command, [string[]]$Arguments, [string]$WorkingDirectory = $root) {
    Push-Location $WorkingDirectory
    try {
        $output = & $Command @Arguments 2>&1
        $code = $LASTEXITCODE
    } finally {
        Pop-Location
    }
    if ($code -ne 0) { throw "$Command failed (exit code $code)." }
    $output | Write-Host
    return ($output -join "`n")
}

function Invoke-Demos {
    foreach ($project in @('demos\Aibou.Playground', 'demos\Bellhop', 'demos\Lamplighters', 'samples\Aibou.Samples.WebDemo')) {
        Invoke-Native 'dotnet' @('build', $project, '-c', 'Release', '-t:Compile', '-warnaserror')
    }
}

function Invoke-Stress {
    Invoke-Native 'pwsh' @('-NoProfile', '-File', 'scripts\framework-stress.ps1')
}

function Invoke-Perf {
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--project', 'tests\Aibou.Benchmarks', '--', '--perf-floor')
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--no-build', '--project', 'tests\Aibou.Benchmarks', '--', '--perf-contracts', '--samples', '100', '--warmup', '10', '--report', 'artifacts\perf-contracts.json')
    $report = Get-Content -Raw 'artifacts\perf-contracts.json' | ConvertFrom-Json
    $required = @('math.scalar', 'math.vector-transform', 'memory.linear-arena', 'memory.unmanaged-pool',
        'world.10k-entity-update', 'host.startup', 'host.bare-tick', 'host.8-subsystem-tick', 'host.teardown',
        'streaming.manifest-load-unload', 'streaming.idle-128-cells', 'resources.create-dispose-soak')
    foreach ($name in $required) {
        $row = @($report.Workloads | Where-Object Name -eq $name)
        if ($row.Count -ne 1 -or $row[0].Samples -ne 100 -or $null -eq $row[0].P99Ms) {
            throw "Incomplete performance report for $name"
        }
    }
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--no-build', '--project', 'tests\Aibou.Benchmarks', '--', '--perf-epic12', '--only', 'workers', '--disposal-iterations', '5', '--report', 'artifacts\epic12-workers.json')
    $cycles = (Get-Content -Raw 'artifacts\epic12-workers.json' | ConvertFrom-Json).WorkerDisposalCycles
    if ($cycles.Count -ne 5) { throw 'Incomplete worker disposal profile' }
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--no-build', '--project', 'tests\Aibou.Benchmarks', '--', '--filter', '*UploadQueryBenchmarks*', '--job', 'short', '--buildTimeout', '600', '--exporters', 'JSON')
    $queryReport = Get-ChildItem 'BenchmarkDotNet.Artifacts\results' -Filter '*UploadQueryBenchmarks*.json' | Select-Object -First 1
    if (!$queryReport) { throw 'No query benchmark report' }
    $cases = (Get-Content -Raw $queryReport.FullName | ConvertFrom-Json).Benchmarks
    if ($cases.Count -ne 9 -or ($cases | Where-Object { !$_.Statistics })) { throw 'Missing query measurements' }
}

function Invoke-Rehearse {
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--project', 'demos/Bellhop/Bellhop.csproj', '--', '--rehearse')
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--project', 'demos/Aibou.Playground/Aibou.Playground.csproj', '--', '--rehearse')
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--project', 'demos/Lamplighters/Lamplighters.csproj', '--', '--rehearse')
}

function Invoke-LinuxBuild {
    Invoke-Native 'dotnet' @('build', 'src/graphics/Aibou.RHI.Vulkan/Aibou.RHI.Vulkan.csproj', '-c', 'Release')
    Invoke-Native 'dotnet' @('build', 'src/platforms/Aibou.Platform.Linux/Aibou.Platform.Linux.csproj', '-c', 'Release')
    Invoke-Native 'dotnet' @('build', 'src/audio/Aibou.Audio.Sdl3/Aibou.Audio.Sdl3.csproj', '-c', 'Release')
}

function Invoke-LinuxTest {
    $video = $env:SDL_VIDEODRIVER
    $audio = $env:SDL_AUDIODRIVER
    $env:SDL_VIDEODRIVER = 'dummy'
    $env:SDL_AUDIODRIVER = 'dummy'
    try {
        Invoke-Native 'dotnet' @('test', 'tests/Aibou.UnitTests/Aibou.UnitTests.csproj', '-c', 'Release', '-m:1', '--verbosity', 'minimal')
    } finally {
        $env:SDL_VIDEODRIVER = $video
        $env:SDL_AUDIODRIVER = $audio
    }
}

function Invoke-LinuxRehearse {
    Invoke-Native 'dotnet' @('run', '-c', 'Release', '--project', 'demos/Bellhop/Bellhop.csproj', '--', '--rehearse')
}

function Invoke-LinuxPublish {
    Invoke-Native 'dotnet' @('publish', 'demos/Bellhop/Bellhop.csproj', '-c', 'Release', '-r', 'linux-arm64', '--self-contained', '-o', 'artifacts/bellhop-linux-arm64')
}

function Invoke-Precommit {
    Invoke-FormatFiles (Get-ChangedCsFiles '' -Staged)
    Invoke-Native 'git' @('diff', '--check')
    Invoke-Native 'git' @('diff', '--cached', '--check')
}

function Write-Timings {
    Write-Host "`n[build] Timing summary"
    foreach ($entry in $timings) {
        Write-Host ('[build] {0,-16} {1,7:F1}s' -f $entry.Stage, $entry.Seconds)
    }
    Write-Host ('[build] total            {0,7:F1}s' -f $total.Elapsed.TotalSeconds)
}

$timings = [System.Collections.Generic.List[object]]::new()
$total = [System.Diagnostics.Stopwatch]::StartNew()
foreach ($stage in $expandedStages) {
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    Write-Host "`n[build] $stage"
    try {
        switch ($stage) {
            bridges { Invoke-Bridges }
            build { Invoke-Build }
            format { Invoke-Format }
            test { Invoke-Test }
            api { Invoke-Api }
            aot { Invoke-Aot }
            packages { Invoke-Packages }
            demos { Invoke-Demos }
            stress { Invoke-Stress }
            perf { Invoke-Perf }
            rehearse { Invoke-Rehearse }
            'linux-build' { Invoke-LinuxBuild }
            'linux-test' { Invoke-LinuxTest }
            'linux-rehearse' { Invoke-LinuxRehearse }
            'linux-publish' { Invoke-LinuxPublish }
            precommit { Invoke-Precommit }
        }
    } catch {
        $timings.Add([pscustomobject]@{ Stage = $stage; Seconds = $timer.Elapsed.TotalSeconds })
        Write-Timings
        Write-Host "[build] FAILED: ${stage}: $($_.Exception.Message)" -ForegroundColor Red
        exit 1
    }
    $timings.Add([pscustomobject]@{ Stage = $stage; Seconds = $timer.Elapsed.TotalSeconds })
}
Write-Timings

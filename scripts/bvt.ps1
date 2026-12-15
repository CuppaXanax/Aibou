<#
.SYNOPSIS
    Runs Aibou's local dual-target BVT (Windows + browser-wasm) regression gate.
.DESCRIPTION
    Verifies both first-class targets in one command:
      0. Strict TypeScript compilation of all three browser bridges
      1. Windows build (Aibou.slnx, Release)
      2. All Unit + Integration E2E tests (D3D12, Jolt, Box2D, Virtualized Geometry, Platform Boundaries)
      3. Browser WebAssembly build (Aibou.Samples.WebDemo + joltc.a static link)
    Pass -PublishWeb to also run full Release browser-wasm publish (including IL trimming + Emscripten link).
#>
[CmdletBinding()]
param(
    [switch]$PublishWeb,
    [switch]$BridgesOnly
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$sw = [System.Diagnostics.Stopwatch]::StartNew()

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    $stepSw = [System.Diagnostics.Stopwatch]::StartNew()
    Write-Host "`n[BVT] ==> $Name" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "[BVT] FAILED: $Name (exit code $LASTEXITCODE)"
    }
    Write-Host ("[BVT] OK: {0} ({1:F1}s)" -f $Name, $stepSw.Elapsed.TotalSeconds) -ForegroundColor Green
}

function Test-NpmDirectory([string]$Dir, [string]$OriginalPath) {
    if (!(Test-Path (Join-Path $Dir "node.exe")) -or
        !(Test-Path (Join-Path $Dir "npm.cmd")) -or
        !(Test-Path (Join-Path $Dir "node_modules\npm\bin\npm-cli.js"))) {
        return $false
    }
    $env:PATH = "$Dir;$OriginalPath"
    & (Join-Path $Dir "npm.cmd") --version *> $null
    return $LASTEXITCODE -eq 0
}

Invoke-Step "0/4 TypeScript Web Bridges (strict tsc)" {
    $toolDirs = [System.Collections.Generic.List[string]]::new()
    foreach ($tool in @("node.exe", "npm.cmd")) {
        $found = Get-Command $tool -ErrorAction SilentlyContinue
        if ($found) { $toolDirs.Add((Split-Path -Parent $found.Source)) }
    }

    $bootstrap = Join-Path $repoRoot ".node-bootstrap"
    if (Test-Path $bootstrap) {
        Get-ChildItem $bootstrap -Directory | ForEach-Object { $toolDirs.Add($_.FullName) }
    }
    $packRoot = "C:\Program Files\dotnet\packs"
    if (Test-Path $packRoot) {
        Get-ChildItem $packRoot -Directory -Filter "Microsoft.NET.Runtime.Emscripten.*.Node.*" |
            ForEach-Object {
                Get-ChildItem $_.FullName -Directory -ErrorAction SilentlyContinue |
                    ForEach-Object { $toolDirs.Add((Join-Path $_.FullName "tools\bin")) }
            }
    }

    $originalPath = $env:PATH
    $npmReady = $false
    foreach ($dir in ($toolDirs | Select-Object -Unique)) {
        if (Test-NpmDirectory $dir $originalPath) { $npmReady = $true; break }
    }
    if (!$npmReady) {
        # Some .NET Emscripten packs ship node.exe and npm.cmd without npm's CLI payload.
        $packNode = $toolDirs | ForEach-Object { Join-Path $_ "node.exe" } |
            Where-Object { Test-Path $_ } | Select-Object -First 1
        if (!$packNode) { throw "Node.js was not found on PATH or in the .NET Emscripten pack." }
        $version = & $packNode --version
        if ($version -notmatch '^v\d+\.\d+\.\d+$') { throw "Unexpected Node.js version: $version" }
        $arch = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
            Arm64 { "arm64" }
            X64 { "x64" }
            default { throw "Unsupported Node.js architecture for npm bootstrap." }
        }
        $distribution = "node-$($version.TrimStart('v'))-win-$arch"
        $distributionDir = Join-Path $bootstrap $distribution
        New-Item -ItemType Directory -Force $bootstrap | Out-Null
        $archive = Join-Path $bootstrap "$distribution.zip"
        try {
            Invoke-WebRequest "https://nodejs.org/dist/$version/$distribution.zip" -OutFile $archive
            Expand-Archive $archive -DestinationPath $bootstrap -Force
        } finally {
            Remove-Item $archive -ErrorAction SilentlyContinue
        }
        $npmReady = Test-NpmDirectory $distributionDir $originalPath
        if (!$npmReady) { throw "Could not bootstrap npm from the official Node.js distribution." }
    }

    if (!(Test-Path (Join-Path $repoRoot "node_modules\typescript\bin\tsc")) -or
        !(Test-Path (Join-Path $repoRoot "node_modules\@webgpu\types\dist\index.d.ts")) -or
        !(Test-Path (Join-Path $repoRoot "node_modules\playwright-core\package.json"))) {
        & npm.cmd ci --prefix $repoRoot --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw "npm ci failed." }
    }
    & npm.cmd run build:ts --prefix $repoRoot
}

if ($BridgesOnly) { return }

Invoke-Step "1/4 Build Windows Solution (Aibou.slnx)" {
    dotnet build (Join-Path $repoRoot "Aibou.slnx") -c Release --nologo --verbosity minimal
}

Invoke-Step "2/4 Run Unit + Integration E2E Tests (Windows + D3D12 + Physics + VG)" {
    dotnet test (Join-Path $repoRoot "Aibou.slnx") -c Release --no-build --nologo --verbosity minimal
}

$webProj = Join-Path $repoRoot "samples\Aibou.Samples.WebDemo\Aibou.Samples.WebDemo.csproj"
if ($PublishWeb) {
    Invoke-Step "3/4 Publish Browser WASM + WebGPU + Jolt 3D (Full Link)" {
        dotnet publish $webProj -c Release --nologo --verbosity minimal
    }
} else {
    Invoke-Step "3/4 Build Browser WASM + WebGPU + Jolt 3D" {
        dotnet build $webProj -c Release --nologo --verbosity minimal
    }
}

Write-Host ("`n[BVT] ALL GATES PASSED (Windows + Web) in {0:F1}s" -f $sw.Elapsed.TotalSeconds) -ForegroundColor Green

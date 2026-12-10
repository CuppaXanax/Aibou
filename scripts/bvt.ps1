<#
.SYNOPSIS
    Runs Aibou's local dual-target BVT (Windows + browser-wasm) regression gate.
.DESCRIPTION
    Verifies both first-class targets in one command:
      1. Windows build (Aibou.slnx, Release)
      2. All Unit + Integration E2E tests (D3D12, Jolt, Box2D, Virtualized Geometry, Platform Boundaries)
      3. Browser WebAssembly build (Aibou.Samples.WebDemo + joltc.a static link)
    Pass -PublishWeb to also run full Release browser-wasm publish (including IL trimming + Emscripten link).
#>
[CmdletBinding()]
param(
    [switch]$PublishWeb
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

Invoke-Step "1/3 Build Windows Solution (Aibou.slnx)" {
    dotnet build (Join-Path $repoRoot "Aibou.slnx") -c Release --nologo --verbosity minimal
}

Invoke-Step "2/3 Run Unit + Integration E2E Tests (Windows + D3D12 + Physics + VG)" {
    dotnet test (Join-Path $repoRoot "Aibou.slnx") -c Release --no-build --nologo --verbosity minimal
}

$webProj = Join-Path $repoRoot "samples\Aibou.Samples.WebDemo\Aibou.Samples.WebDemo.csproj"
if ($PublishWeb) {
    Invoke-Step "3/3 Publish Browser WASM + WebGPU + Jolt 3D (Full Link)" {
        dotnet publish $webProj -c Release --nologo --verbosity minimal
    }
} else {
    Invoke-Step "3/3 Build Browser WASM + WebGPU + Jolt 3D" {
        dotnet build $webProj -c Release --nologo --verbosity minimal
    }
}

Write-Host ("`n[BVT] ALL GATES PASSED (Windows + Web) in {0:F1}s" -f $sw.Elapsed.TotalSeconds) -ForegroundColor Green

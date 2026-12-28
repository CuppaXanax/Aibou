[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet("win-x64", "win-arm64", "browser-wasm")]
    [string]$Target,

    [Parameter(Mandatory)]
    [string]$OutputPath
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$nativeRoot = Join-Path $repoRoot "src\plugins\Aibou.Plugin.Jolt\native"
$outputRoot = [IO.Path]::GetFullPath($OutputPath)
$buildRoot = Join-Path $outputRoot "cmake"
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null

if ($Target -in @("win-x64", "win-arm64")) {
    $programFilesX86 = [Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
    $vsRoot = Join-Path $programFilesX86 "Microsoft Visual Studio\2022"
    $vcvars = Get-ChildItem $vsRoot -Filter "vcvarsall.bat" -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $vcvars) {
        throw "Visual Studio Build Tools with the ARM64 C++ toolchain are required to build Aibou Jolt for Windows."
    }

    $cmakeDirectory = Split-Path (Get-Command cmake -ErrorAction Stop).Source
    $ninjaDirectory = Split-Path (Get-Command ninja -ErrorAction Stop).Source
    $vsInstallerDirectory = Join-Path $programFilesX86 "Microsoft Visual Studio\Installer"
    $env:PATH = "$env:SystemRoot\System32;$env:SystemRoot;$env:SystemRoot\System32\Wbem;$vsInstallerDirectory;$cmakeDirectory;$ninjaDirectory"
    $architecture = if ($Target -eq "win-arm64") { "x64_arm64" } else { "x64" }
    $command = 'call "' + $vcvars + '" ' + $architecture + ' >nul && cd /d "' + $repoRoot +
        '" && cmake -S "' + $nativeRoot + '" -B "' + $buildRoot +
        '" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_COMPILER=cl && cmake --build "' +
        $buildRoot + '" --target aibou_jolt --parallel 8'
    & $env:ComSpec /d /s /c $command
    if ($LASTEXITCODE -ne 0) {
        throw "The Windows ARM64 Jolt native build failed with exit code $LASTEXITCODE."
    }

    $builtLibrary = Join-Path $buildRoot "aibou_jolt.dll"
    if (-not (Test-Path $builtLibrary)) {
        throw "CMake did not produce aibou_jolt.dll."
    }
    Copy-Item $builtLibrary -Destination $outputRoot -Force
    exit 0
}

$packsRoot = Join-Path $env:ProgramFiles "dotnet\packs"
$sdkPack = Get-ChildItem -Path $packsRoot -Directory -Filter "Microsoft.NET.Runtime.Emscripten.*.Sdk.*" -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdkPack) {
    throw "No .NET Emscripten SDK pack was found under '$packsRoot'. Install the wasm-tools workload first."
}

$sdkVersionDir = Get-ChildItem -Path $sdkPack.FullName -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
$packParts = $sdkPack.Name -split "\.Sdk\."
$emscriptenVersion = $packParts[0] -replace "^Microsoft\.NET\.Runtime\.Emscripten\.", ""
$ridSuffix = $packParts[1]
$sdkTools = Join-Path $sdkVersionDir.FullName "tools"
$emscripten = Join-Path $sdkTools "emscripten"
$node = Join-Path $packsRoot "Microsoft.NET.Runtime.Emscripten.$emscriptenVersion.Node.$ridSuffix\$($sdkVersionDir.Name)\tools\bin"
$python = Join-Path $packsRoot "Microsoft.NET.Runtime.Emscripten.$emscriptenVersion.Python.$ridSuffix\$($sdkVersionDir.Name)\tools"
$cache = Join-Path $packsRoot "Microsoft.NET.Runtime.Emscripten.$emscriptenVersion.Cache.$ridSuffix\$($sdkVersionDir.Name)\tools\emscripten\cache"
$emcmake = Join-Path $emscripten "emcmake.bat"
if (-not (Test-Path $emcmake) -or -not (Test-Path (Join-Path $node "node.exe")) -or
    -not (Test-Path (Join-Path $python "python.exe"))) {
    throw "The .NET Emscripten SDK pack is missing emcmake, Node.js, or Python."
}

$emConfig = @"
LLVM_ROOT = r'$sdkTools\bin'
BINARYEN_ROOT = r'$sdkTools'
EMSCRIPTEN_ROOT = r'$emscripten'
NODE_JS = r'$(Join-Path $node "node.exe")'
CACHE = r'$cache'
FROZEN_CACHE = True
"@
$emConfigPath = Join-Path $outputRoot ".emscripten"
Set-Content -Path $emConfigPath -Value $emConfig -Encoding Ascii
$env:EM_CONFIG = $emConfigPath
$env:EMSDK_PYTHON = Join-Path $python "python.exe"
$env:PATH = "$emscripten;$sdkTools\bin;$node;$python;$env:PATH"

& $emcmake cmake -S $nativeRoot -B $buildRoot -G Ninja -DCMAKE_BUILD_TYPE=Release `
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5"
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten CMake configuration failed with exit code $LASTEXITCODE."
}

cmake --build $buildRoot --target aibou_jolt --parallel ([Environment]::ProcessorCount)
if ($LASTEXITCODE -ne 0) {
    throw "The browser-WASM Jolt native build failed with exit code $LASTEXITCODE."
}

$builtArchive = Join-Path $buildRoot "libaibou_jolt.a"
$joltArchive = Join-Path $buildRoot "_deps\joltphysics-build\libJolt.a"
if (-not (Test-Path $builtArchive) -or -not (Test-Path $joltArchive)) {
    throw "CMake did not produce both libaibou_jolt.a and libJolt.a."
}
Copy-Item $builtArchive -Destination $outputRoot -Force
Copy-Item $joltArchive -Destination $outputRoot -Force

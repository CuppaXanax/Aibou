<#
.SYNOPSIS
    Reproducibly builds libjoltc.a and libJolt.a for browser-wasm using the installed .NET Emscripten SDK pack.
.DESCRIPTION
    Clones amerkoleci/joltc at a pinned commit into external/joltc/ and builds static WASM SIMD archives into
    external/joltc/build-wasm/lib/ so browser-wasm targets can link Jolt 3D natively into dotnet.native.wasm.
#>
[CmdletBinding()]
param(
    [string]$JoltCCommit = "add2fadd57f06468c1a5f70d0833ad6cf669a95d",
    [switch]$EnableThreads,
    [switch]$ForceRebuild
)

$ErrorActionPreference = "Stop"

$repoRoot  = Split-Path -Parent $PSScriptRoot
$extDir    = Join-Path $repoRoot "external\joltc"
$srcDir    = Join-Path $extDir "src"
$buildDir  = Join-Path $extDir ($EnableThreads ? "build-wasm-mt" : "build-wasm")
$outLibDir = Join-Path $buildDir "lib"
$libJoltc  = Join-Path $outLibDir "joltc.a"
$libJolt   = Join-Path $outLibDir "libJolt.a"

if (-not $ForceRebuild -and (Test-Path $libJoltc) -and (Test-Path $libJolt)) {
    Write-Host "[joltc-wasm] Up-to-date: $outLibDir"
    exit 0
}

# 1. Auto-discover the .NET Emscripten SDK pack (supports win-arm64 and win-x64)
$packsRoot = Join-Path $env:ProgramFiles "dotnet\packs"
$sdkPack = Get-ChildItem -Path $packsRoot -Directory -Filter "Microsoft.NET.Runtime.Emscripten.*.Sdk.*" -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdkPack) {
    throw "No .NET Emscripten SDK pack found under '$packsRoot'. Install the workload first: dotnet workload install wasm-tools"
}

$sdkVersionDir = Get-ChildItem -Path $sdkPack.FullName -Directory | Sort-Object Name -Descending | Select-Object -First 1
$packPrefix = $sdkPack.Name -replace "\.Sdk\.", "."
$ridSuffix  = ($sdkPack.Name -split "\.Sdk\.")[1]
$emVer      = ($sdkPack.Name -split "\.Sdk\.")[0]

$emSdkTools   = Join-Path $sdkVersionDir.FullName "tools"
$nodePackDir  = Join-Path $packsRoot "$emVer.Node.$ridSuffix\$($sdkVersionDir.Name)\tools\bin"
$pyPackDir    = Join-Path $packsRoot "$emVer.Python.$ridSuffix\$($sdkVersionDir.Name)\tools"
$cachePackDir = Join-Path $packsRoot "$emVer.Cache.$ridSuffix\$($sdkVersionDir.Name)\tools\emscripten\cache"

if (-not (Test-Path (Join-Path $emSdkTools "emscripten\emcmake.bat"))) {
    throw "emcmake.bat not found in '$emSdkTools\emscripten'."
}

# 2. Clone and checkout pinned amerkoleci/joltc commit into external/joltc/src
New-Item -ItemType Directory -Force -Path $extDir | Out-Null
if (-not (Test-Path (Join-Path $srcDir ".git"))) {
    Write-Host "[joltc-wasm] Cloning amerkoleci/joltc into $srcDir..."
    git clone https://github.com/amerkoleci/joltc.git $srcDir
    if ($LASTEXITCODE -ne 0) { throw "git clone failed." }
}

Push-Location $srcDir
try {
    git fetch origin $JoltCCommit --depth 1 2>$null
    git checkout --quiet $JoltCCommit
    if ($LASTEXITCODE -ne 0) { throw "git checkout $JoltCCommit failed." }
} finally {
    Pop-Location
}

# 3. Generate local Emscripten config referencing the .NET pack
$emConfigPath = Join-Path $extDir ".emscripten"
@"
LLVM_ROOT = r'$emSdkTools\bin'
BINARYEN_ROOT = r'$emSdkTools'
EMSCRIPTEN_ROOT = r'$emSdkTools\emscripten'
NODE_JS = r'$nodePackDir\node.exe'
CACHE = r'$cachePackDir'
FROZEN_CACHE = True
"@ | Set-Content -Path $emConfigPath -Encoding Ascii

$env:EM_CONFIG    = $emConfigPath
$env:EMSDK_PYTHON = Join-Path $pyPackDir "python.exe"
$env:PATH         = "$emSdkTools\emscripten;$emSdkTools\bin;$nodePackDir;$pyPackDir;$env:PATH"

$generator = if (Get-Command ninja -ErrorAction SilentlyContinue) { "Ninja" } else { "MinGW Makefiles" }
$threadFlags = $EnableThreads ? "-pthread" : ""
Write-Host "[joltc-wasm] Configuring CMake ($generator, WASM SIMD=ON, Threads=$($EnableThreads.IsPresent))..."

& (Join-Path $emSdkTools "emscripten\emcmake.bat") cmake -S $srcDir -B $buildDir -G $generator `
    -DCMAKE_BUILD_TYPE=Release `
    -DCMAKE_C_FLAGS="$threadFlags" `
    -DCMAKE_CXX_FLAGS="$threadFlags" `
    -DUSE_WASM_SIMD=ON `
    -DJPH_SAMPLES=OFF `
    -DJPH_TESTS=OFF `
    -DJPH_INSTALL=OFF `
    -DINTERPROCEDURAL_OPTIMIZATION=OFF `
    -DDEBUG_RENDERER_IN_DEBUG_AND_RELEASE=OFF `
    -DDEBUG_RENDERER_IN_DISTRIBUTION=OFF `
    -DPROFILER_IN_DEBUG_AND_RELEASE=OFF `
    -DPROFILER_IN_DISTRIBUTION=OFF `
    -DCPP_EXCEPTIONS_ENABLED=OFF `
    -DCPP_RTTI_ENABLED=OFF
if ($LASTEXITCODE -ne 0) { throw "CMake configure failed." }

Write-Host "[joltc-wasm] Building libjoltc.a + libJolt.a..."
cmake --build $buildDir --target joltc -j ([Environment]::ProcessorCount)
if ($LASTEXITCODE -ne 0) { throw "CMake build failed." }

# Ensure archives live in $outLibDir with joltc.a matching JoltPhysicsSharp's [DllImport("joltc")] module name
New-Item -ItemType Directory -Force -Path $outLibDir | Out-Null
Get-ChildItem -Path $buildDir -Recurse -Filter "*.a" | ForEach-Object {
    $destName = if ($_.Name -eq "libjoltc.a") { "joltc.a" } else { $_.Name }
    $destPath = Join-Path $outLibDir $destName
    if ($_.FullName -ne $destPath) {
        Copy-Item $_.FullName -Destination $destPath -Force
    }
}

if (-not (Test-Path $libJoltc) -or -not (Test-Path $libJolt)) {
    throw "Expected joltc.a and libJolt.a in $outLibDir."
}

Write-Host "[joltc-wasm] Built successfully:"
Get-ChildItem $outLibDir -Filter "*.a" | ForEach-Object {
    Write-Host ("  {0} ({1:F2} MB)" -f $_.Name, ($_.Length / 1MB))
}

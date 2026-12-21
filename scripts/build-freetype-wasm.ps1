[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath,
    [switch]$ForceRebuild
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$workRoot = Join-Path $repositoryRoot "artifacts\freetype-wasm"
$archivePath = Join-Path $workRoot "freetype-2.13.2.tar.xz"
$sourceRoot = Join-Path $workRoot "freetype-2.13.2"
$buildRoot = Join-Path $workRoot "build"
$expectedHash = "12991c4e55c506dd7f9b765933e62fd2be2e06d421505d7950a132e4f1bb484d"
$sourceUrl = "https://downloads.sourceforge.net/project/freetype/freetype2/2.13.2/freetype-2.13.2.tar.xz"

if (-not $ForceRebuild -and (Test-Path $OutputPath)) {
    Write-Host "[freetype-wasm] Up-to-date: $OutputPath"
    exit 0
}

New-Item -ItemType Directory -Force -Path $workRoot | Out-Null
if (-not (Test-Path $archivePath)) {
    $curl = Get-Command curl -CommandType Application -ErrorAction Stop
    & $curl.Source --fail --location --retry 3 --output $archivePath $sourceUrl
    if ($LASTEXITCODE -ne 0) {
        throw "Downloading the pinned FreeType source archive failed."
    }
}

$actualHash = (Get-FileHash -Path $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualHash -ne $expectedHash) {
    throw "FreeType source archive SHA-256 mismatch: expected $expectedHash, received $actualHash."
}

if (-not (Test-Path (Join-Path $sourceRoot "CMakeLists.txt"))) {
    $tar = Get-Command tar -CommandType Application -ErrorAction Stop
    & $tar.Source -xf $archivePath -C $workRoot
    if ($LASTEXITCODE -ne 0) {
        throw "Extracting the pinned FreeType source archive failed."
    }
}

$dotnet = Get-Command dotnet -CommandType Application -ErrorAction Stop
$dotnetRoot = if ($env:DOTNET_ROOT) {
    $env:DOTNET_ROOT
} elseif ($IsWindows) {
    Join-Path $env:ProgramFiles "dotnet"
} else {
    $sdkBase = (& $dotnet.Source --info | Select-String '^\s*Base Path:\s*(.+)$' | Select-Object -First 1).Matches.Groups[1].Value.Trim()
    Split-Path (Split-Path $sdkBase -Parent) -Parent
}
$packsRoot = Join-Path $dotnetRoot "packs"
$sdkPack = Get-ChildItem -Path $packsRoot -Directory -Filter "Microsoft.NET.Runtime.Emscripten.*.Sdk.*" |
    Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdkPack) {
    throw "No .NET Emscripten SDK pack was found under '$packsRoot'. Install the wasm-tools workload."
}

$sdkVersion = Get-ChildItem -Path $sdkPack.FullName -Directory | Sort-Object Name -Descending | Select-Object -First 1
$packPrefix = $sdkPack.Name -replace "\.Sdk\..*$", ""
$rid = ($sdkPack.Name -split "\.Sdk\.")[-1]
$tools = Join-Path $sdkVersion.FullName "tools"
$emscripten = Join-Path $tools "emscripten"
$nodePack = Get-ChildItem -Path $packsRoot -Directory -Filter "$packPrefix.Node.$rid" | Select-Object -First 1
$pythonPack = Get-ChildItem -Path $packsRoot -Directory -Filter "$packPrefix.Python.$rid" | Select-Object -First 1
$cachePack = Get-ChildItem -Path $packsRoot -Directory -Filter "$packPrefix.Cache.$rid" | Select-Object -First 1
if (-not $nodePack -or -not $pythonPack -or -not $cachePack) {
    throw "The Emscripten workload is missing its matching Node, Python, or Cache pack."
}

$nodeExecutable = Get-ChildItem -Path $nodePack.FullName -Recurse -File |
    Where-Object Name -In @("node.exe", "node") | Select-Object -First 1
$pythonExecutable = Get-ChildItem -Path $pythonPack.FullName -Recurse -File |
    Where-Object Name -In @("python.exe", "python3", "python") | Select-Object -First 1
$emcmakeName = if ($IsWindows) { "emcmake.bat" } else { "emcmake" }
$emcmake = Join-Path $emscripten $emcmakeName
if (-not $nodeExecutable -or -not $pythonExecutable -or -not (Test-Path $emcmake)) {
    throw "The Emscripten tool pack does not contain emcmake, Node, or Python."
}

$cacheRoot = Join-Path $cachePack.FullName "$($sdkVersion.Name)\tools\emscripten\cache"
if (-not (Test-Path $cacheRoot)) {
    $cacheRoot = Join-Path $cachePack.FullName "$($sdkVersion.Name)\tools\cache"
}
$configPath = Join-Path $workRoot ".emscripten"
$llvmRoot = Join-Path $tools "bin"
$binaryenRoot = $tools
$config = @"
LLVM_ROOT = r'$llvmRoot'
BINARYEN_ROOT = r'$binaryenRoot'
EMSCRIPTEN_ROOT = r'$emscripten'
NODE_JS = r'$($nodeExecutable.FullName)'
CACHE = r'$cacheRoot'
FROZEN_CACHE = True
"@
Set-Content -Path $configPath -Value $config -Encoding Ascii
$env:EM_CONFIG = $configPath
$env:EMSDK_PYTHON = $pythonExecutable.FullName
$env:PATH = "$emscripten$([IO.Path]::PathSeparator)$llvmRoot$([IO.Path]::PathSeparator)$($nodeExecutable.DirectoryName)$([IO.Path]::PathSeparator)$($pythonExecutable.DirectoryName)$([IO.Path]::PathSeparator)$env:PATH"

$generator = if (Get-Command ninja -CommandType Application -ErrorAction SilentlyContinue) {
    "Ninja"
} elseif ($IsWindows) {
    "MinGW Makefiles"
} else {
    "Unix Makefiles"
}
& $emcmake cmake -S $sourceRoot -B $buildRoot -G $generator `
    -DCMAKE_BUILD_TYPE=Release `
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5" `
    -DCMAKE_POSITION_INDEPENDENT_CODE=ON `
    -DBUILD_SHARED_LIBS=OFF `
    -DFT_DISABLE_ZLIB=TRUE `
    -DFT_DISABLE_BZIP2=TRUE `
    -DFT_DISABLE_PNG=TRUE `
    -DFT_DISABLE_HARFBUZZ=TRUE `
    -DFT_DISABLE_BROTLI=TRUE `
    -DSKIP_INSTALL_HEADERS=TRUE `
    -DSKIP_INSTALL_LIBRARIES=TRUE `
    -DSKIP_INSTALL_ALL=TRUE
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten CMake configuration failed for FreeType."
}

cmake --build $buildRoot --config Release --target freetype --parallel ([Environment]::ProcessorCount)
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten failed to build the FreeType static library."
}

$staticLibrary = Get-ChildItem -Path $buildRoot -Recurse -File -Filter "libfreetype.a" | Select-Object -First 1
if (-not $staticLibrary) {
    throw "The Emscripten build did not produce libfreetype.a."
}

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputPath) | Out-Null
Copy-Item -Path $staticLibrary.FullName -Destination $OutputPath -Force
Write-Host "[freetype-wasm] Built FreeType 2.13.2 static archive: $OutputPath"

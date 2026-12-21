[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputPath,
    [switch]$ForceRebuild
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$freetypeVersion = "2.15.0"
$workRoot = Join-Path $repositoryRoot "artifacts\freetype-wasm-$freetypeVersion"
$archivePath = Join-Path $workRoot "freetype-$freetypeVersion.tar.gz"
$sourceRoot = Join-Path $workRoot "freetype-$freetypeVersion"
$buildRoot = Join-Path $workRoot "freetype-build"
$dependencyRoot = Join-Path $workRoot "dependencies"
$expectedHash = "9186627467a616d9a9e3e574748ac0c45fa77398e6364edef3041a8ba8d92f64"
$sourceUrl = "https://downloads.sourceforge.net/project/freetype/freetype2/$freetypeVersion/freetype-$freetypeVersion.tar.gz"
$zlibVersion = "1.3.2"
$zlibArchive = Join-Path $workRoot "zlib-$zlibVersion.tar.gz"
$zlibSource = Join-Path $workRoot "zlib-$zlibVersion"
$zlibBuild = Join-Path $workRoot "zlib-build"
$zlibUrl = "https://github.com/madler/zlib/archive/refs/tags/v$zlibVersion.tar.gz"
$expectedZlibSha512 = "16fea4df307a68cf0035858abe2fd550250618a97590e202037acd18a666f57afc10f8836cbbd472d54a0e76539d0e558cb26f059d53de52ff90634bbf4f47d4"
$expectedPngVersion = "1.6.58"
$pngArchive = Join-Path $workRoot "libpng-$expectedPngVersion.tar.gz"
$pngSource = Join-Path $workRoot "libpng-$expectedPngVersion"
$pngBuild = Join-Path $workRoot "libpng-build"
$pngUrl = "https://storage.googleapis.com/webassembly/emscripten-ports/libpng-$expectedPngVersion.tar.gz"
$expectedPngSha512 = "177d81fd1ba1a46ff64da7f24260814876bd0a27ee5bed6dc9dbdd1fe28f3a67cb6f11c74a68f8380a9a7ab0d95c0022b847b1a3e4d939f2a562274627205789"
$outputDirectory = Split-Path -Parent $OutputPath
$pngOutputPath = Join-Path $outputDirectory "libpng.a"
$zlibOutputPath = Join-Path $outputDirectory "libz.a"
$licensesOutputPath = Join-Path $outputDirectory "licenses"
$freetypeLicenseOutputPath = Join-Path $licensesOutputPath "FreeType.txt"
$pngLicenseOutputPath = Join-Path $licensesOutputPath "libpng.txt"
$zlibLicenseOutputPath = Join-Path $licensesOutputPath "zlib.txt"

if (-not $ForceRebuild -and (Test-Path $OutputPath) -and
    (Test-Path $pngOutputPath) -and (Test-Path $zlibOutputPath) -and
    (Test-Path $freetypeLicenseOutputPath) -and (Test-Path $pngLicenseOutputPath) -and
    (Test-Path $zlibLicenseOutputPath)) {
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

foreach ($sourceArchive in @(
    @{ Path = $zlibArchive; Url = $zlibUrl; Hash = $expectedZlibSha512; Name = "zlib" },
    @{ Path = $pngArchive; Url = $pngUrl; Hash = $expectedPngSha512; Name = "libpng" }
)) {
    if (-not (Test-Path $sourceArchive.Path)) {
        $curl = Get-Command curl -CommandType Application -ErrorAction Stop
        & $curl.Source --fail --location --retry 3 --output $sourceArchive.Path $sourceArchive.Url
        if ($LASTEXITCODE -ne 0) {
            throw "Downloading the pinned $($sourceArchive.Name) source archive failed."
        }
    }

    $actualSourceHash = (Get-FileHash -Path $sourceArchive.Path -Algorithm SHA512).Hash.ToLowerInvariant()
    if ($actualSourceHash -ne $sourceArchive.Hash) {
        throw "$($sourceArchive.Name) source archive SHA-512 mismatch: expected $($sourceArchive.Hash), received $actualSourceHash."
    }
}

if (-not (Test-Path (Join-Path $sourceRoot "CMakeLists.txt"))) {
    $tar = Get-Command tar -CommandType Application -ErrorAction Stop
    & $tar.Source -xf $archivePath -C $workRoot
    if ($LASTEXITCODE -ne 0) {
        throw "Extracting the pinned FreeType source archive failed."
    }
}

foreach ($source in @(
    @{ Path = $zlibSource; Archive = $zlibArchive; Name = "zlib" },
    @{ Path = $pngSource; Archive = $pngArchive; Name = "libpng" }
)) {
    if (-not (Test-Path (Join-Path $source.Path "CMakeLists.txt"))) {
        $tar = Get-Command tar -CommandType Application -ErrorAction Stop
        & $tar.Source -xf $source.Archive -C $workRoot
        if ($LASTEXITCODE -ne 0) {
            throw "Extracting the pinned $($source.Name) source archive failed."
        }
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
$wasmCompileFlags = "-fwasm-exceptions -sWASM_LEGACY_EXCEPTIONS=0 -msimd128"

New-Item -ItemType Directory -Force -Path $dependencyRoot | Out-Null
& $emcmake cmake -S $zlibSource -B $zlibBuild -G $generator `
    -DCMAKE_BUILD_TYPE=Release `
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5" `
    -DCMAKE_POSITION_INDEPENDENT_CODE=ON `
    "-DCMAKE_C_FLAGS=$wasmCompileFlags" `
    -DBUILD_SHARED_LIBS=OFF `
    -DZLIB_BUILD_SHARED=OFF `
    -DZLIB_BUILD_STATIC=ON `
    -DZLIB_BUILD_TESTING=OFF `
    "-DCMAKE_INSTALL_PREFIX=$dependencyRoot"
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten CMake configuration failed for zlib."
}

cmake --build $zlibBuild --config Release --target install --parallel ([Environment]::ProcessorCount)
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten failed to build zlib."
}

$zlibLibrary = Get-ChildItem -Path (Join-Path $dependencyRoot "lib") -Recurse -File -Filter "libz.a" |
    Select-Object -First 1
if (-not $zlibLibrary) {
    throw "The Emscripten build did not produce the pinned zlib archive."
}

& $emcmake cmake -S $pngSource -B $pngBuild -G $generator `
    -DCMAKE_BUILD_TYPE=Release `
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5" `
    -DCMAKE_POSITION_INDEPENDENT_CODE=ON `
    "-DCMAKE_C_FLAGS=$wasmCompileFlags" `
    -DBUILD_SHARED_LIBS=OFF `
    -DPNG_SHARED=OFF `
    -DPNG_STATIC=ON `
    -DPNG_TESTS=OFF `
    -DPNG_TOOLS=OFF `
    "-DZLIB_ROOT=$dependencyRoot" `
    "-DZLIB_INCLUDE_DIR=$dependencyRoot\include" `
    "-DZLIB_LIBRARY=$($zlibLibrary.FullName)" `
    "-DCMAKE_INSTALL_PREFIX=$dependencyRoot"
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten CMake configuration failed for libpng."
}

cmake --build $pngBuild --config Release --target install --parallel ([Environment]::ProcessorCount)
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten failed to build libpng."
}

$pngLibrary = Get-ChildItem -Path (Join-Path $dependencyRoot "lib") -Recurse -File -Filter "*png*.a" |
    Select-Object -First 1
if (-not $pngLibrary) {
    throw "The Emscripten build did not produce the pinned libpng archive."
}

& $emcmake cmake -S $sourceRoot -B $buildRoot -G $generator `
    -DCMAKE_BUILD_TYPE=Release `
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5" `
    -DCMAKE_POSITION_INDEPENDENT_CODE=ON `
    "-DCMAKE_C_FLAGS=$wasmCompileFlags" `
    -DBUILD_SHARED_LIBS=OFF `
    "-DCMAKE_PREFIX_PATH=$dependencyRoot" `
    "-DZLIB_INCLUDE_DIR=$dependencyRoot\include" `
    "-DZLIB_LIBRARY=$($zlibLibrary.FullName)" `
    "-DPNG_PNG_INCLUDE_DIR=$dependencyRoot\include" `
    "-DPNG_LIBRARY=$($pngLibrary.FullName)" `
    -DFT_DISABLE_ZLIB=FALSE `
    -DFT_DISABLE_BZIP2=TRUE `
    -DFT_DISABLE_PNG=FALSE `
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
Copy-Item -Path $pngLibrary.FullName -Destination $pngOutputPath -Force
Copy-Item -Path $zlibLibrary.FullName -Destination $zlibOutputPath -Force
New-Item -ItemType Directory -Force -Path $licensesOutputPath | Out-Null
Copy-Item -Path (Join-Path $sourceRoot "docs\FTL.TXT") `
    -Destination $freetypeLicenseOutputPath -Force
Copy-Item -Path (Join-Path $pngSource "LICENSE") `
    -Destination $pngLicenseOutputPath -Force
Copy-Item -Path (Join-Path $zlibSource "LICENSE") `
    -Destination $zlibLicenseOutputPath -Force
Write-Host "[freetype-wasm] Built FreeType $freetypeVersion with libpng and zlib: $OutputPath"

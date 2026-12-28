[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet("win-x64", "win-arm64", "linux-x64", "linux-arm64", "browser-wasm")]
    [string]$Target,

    [Parameter(Mandatory)]
    [string]$OutputPath,

    [string]$JoltSourceDir = $env:AIBOU_JOLT_SOURCE_DIR,

    [switch]$Clean
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$nativeRoot = Join-Path $repoRoot "src" "plugins" "Aibou.Plugin.Jolt" "native"
$outputRoot = [IO.Path]::GetFullPath($OutputPath)
$buildRoot = Join-Path $outputRoot "cmake"
$parallelJobs = [Math]::Max(1, [Environment]::ProcessorCount)

if ($Clean -and (Test-Path $buildRoot)) {
    Remove-Item -Recurse -Force $buildRoot
}
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null

$cmakeArgs = @(
    "-S", $nativeRoot,
    "-B", $buildRoot,
    "-G", "Ninja",
    "-DCMAKE_BUILD_TYPE=Release"
)
if (-not [string]::IsNullOrWhiteSpace($JoltSourceDir)) {
    $resolvedJolt = [IO.Path]::GetFullPath($JoltSourceDir)
    if (-not (Test-Path $resolvedJolt)) {
        throw "JoltSourceDir was specified but does not exist: '$resolvedJolt'."
    }
    $cmakeArgs += "-DFETCHCONTENT_SOURCE_DIR_JOLTPHYSICS=$resolvedJolt"
}

function Find-VisualStudioVcVars {
    $programFilesX86 = [Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
    $vswhere = Join-Path $programFilesX86 "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $installPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath 2>$null |
            Select-Object -First 1
        if ($installPath) {
            $candidate = Join-Path $installPath "VC\Auxiliary\Build\vcvarsall.bat"
            if (Test-Path $candidate) {
                return $candidate
            }
        }
    }

    $vsBase = Join-Path $programFilesX86 "Microsoft Visual Studio"
    if (Test-Path $vsBase) {
        $found = Get-ChildItem $vsBase -Filter "vcvarsall.bat" -Recurse -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
        if ($found) {
            return $found
        }
    }

    throw "Visual Studio Build Tools with C++ (vcvarsall.bat) are required to build Aibou Jolt for Windows. Run: winget configure -f tools\dev-toolchain.dsc.yaml"
}

function Find-DotNetPacksRoot {
    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
        $candidates += (Join-Path $env:DOTNET_ROOT "packs")
    }
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($dotnetCmd) {
        $dotnetBin = Split-Path -Parent $dotnetCmd.Source
        $candidates += (Join-Path $dotnetBin "packs")
    }
    if ($IsWindows) {
        $candidates += (Join-Path $env:ProgramFiles "dotnet\packs")
    }
    else {
        $candidates += "/usr/share/dotnet/packs"
        $candidates += "/usr/lib/dotnet/packs"
        $candidates += (Join-Path $HOME ".dotnet/packs")
    }

    foreach ($dir in ($candidates | Select-Object -Unique)) {
        if ($dir -and (Test-Path $dir)) {
            $match = Get-ChildItem -Path $dir -Directory -Filter "Microsoft.NET.Runtime.Emscripten.*.Sdk.*" -ErrorAction SilentlyContinue |
                Select-Object -First 1
            if ($match) {
                return $dir
            }
        }
    }

    throw "No .NET Emscripten SDK pack was found. Install it with: dotnet workload install wasm-tools"
}

function Write-BuildReceipt([string[]]$Files) {
    foreach ($file in $Files) {
        $hash = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
        $kb = [Math]::Round((Get-Item $file).Length / 1KB, 1)
        Write-Host "[aibou_jolt] $Target -> $(Split-Path -Leaf $file) ($kb KB, sha256:$($hash.Substring(0, 12)))"
    }
}

if ($Target -in @("win-x64", "win-arm64")) {
    if (-not $IsWindows) {
        throw "Building '$Target' requires a Windows host with Visual Studio C++ Build Tools."
    }

    $vcvars = Find-VisualStudioVcVars
    $hostArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    $vcArch = switch ($Target) {
        "win-arm64" { if ($hostArch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { "arm64" } else { "x64_arm64" } }
        "win-x64"   { if ($hostArch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { "arm64_x64" } else { "x64" } }
    }

    $cmakeDir = Split-Path (Get-Command cmake -ErrorAction Stop).Source
    $ninjaDir = Split-Path (Get-Command ninja -ErrorAction Stop).Source
    $programFilesX86 = [Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
    $vsInstallerDir = Join-Path $programFilesX86 "Microsoft Visual Studio\Installer"
    $env:PATH = "$env:SystemRoot\System32;$env:SystemRoot;$env:SystemRoot\System32\Wbem;$vsInstallerDir;$cmakeDir;$ninjaDir"

    $extraCmake = ($cmakeArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $cmdLine = 'call "' + $vcvars + '" ' + $vcArch + ' >nul && cd /d "' + $repoRoot +
        '" && cmake ' + $extraCmake + ' -DCMAKE_CXX_COMPILER=cl && cmake --build "' +
        $buildRoot + '" --target aibou_jolt --parallel ' + $parallelJobs
    & $env:ComSpec /d /s /c $cmdLine
    if ($LASTEXITCODE -ne 0) {
        throw "Jolt native build for '$Target' failed with exit code $LASTEXITCODE."
    }

    $builtLibrary = Join-Path $buildRoot "aibou_jolt.dll"
    if (-not (Test-Path $builtLibrary)) {
        throw "CMake did not produce aibou_jolt.dll for '$Target'."
    }
    $dest = Join-Path $outputRoot "aibou_jolt.dll"
    Copy-Item $builtLibrary -Destination $dest -Force
    Write-BuildReceipt @($dest)
    exit 0
}

if ($Target -in @("linux-x64", "linux-arm64")) {
    if (-not $IsLinux) {
        throw "Building '$Target' requires a Linux host (or container) with cmake, ninja, and g++."
    }

    $hostArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if ($Target -eq "linux-arm64" -and $hostArch -ne [System.Runtime.InteropServices.Architecture]::Arm64) {
        $crossC = Get-Command aarch64-linux-gnu-gcc -ErrorAction SilentlyContinue
        $crossCxx = Get-Command aarch64-linux-gnu-g++ -ErrorAction SilentlyContinue
        if (-not $crossC -or -not $crossCxx) {
            throw "Cross-compiling 'linux-arm64' requires aarch64-linux-gnu-gcc and aarch64-linux-gnu-g++ (sudo apt-get install g++-aarch64-linux-gnu)."
        }
        $cmakeArgs += @(
            "-DCMAKE_SYSTEM_NAME=Linux",
            "-DCMAKE_SYSTEM_PROCESSOR=aarch64",
            "-DCMAKE_C_COMPILER=$($crossC.Source)",
            "-DCMAKE_CXX_COMPILER=$($crossCxx.Source)"
        )
    }
    elseif ($Target -eq "linux-x64" -and $hostArch -ne [System.Runtime.InteropServices.Architecture]::X64) {
        $crossC = Get-Command x86_64-linux-gnu-gcc -ErrorAction SilentlyContinue
        $crossCxx = Get-Command x86_64-linux-gnu-g++ -ErrorAction SilentlyContinue
        if (-not $crossC -or -not $crossCxx) {
            throw "Cross-compiling 'linux-x64' requires x86_64-linux-gnu-gcc and x86_64-linux-gnu-g++."
        }
        $cmakeArgs += @(
            "-DCMAKE_SYSTEM_NAME=Linux",
            "-DCMAKE_SYSTEM_PROCESSOR=x86_64",
            "-DCMAKE_C_COMPILER=$($crossC.Source)",
            "-DCMAKE_CXX_COMPILER=$($crossCxx.Source)"
        )
    }

    & cmake @cmakeArgs
    if ($LASTEXITCODE -ne 0) {
        throw "CMake configuration for '$Target' failed with exit code $LASTEXITCODE."
    }

    & cmake --build $buildRoot --target aibou_jolt --parallel $parallelJobs
    if ($LASTEXITCODE -ne 0) {
        throw "Jolt native build for '$Target' failed with exit code $LASTEXITCODE."
    }

    $builtLibrary = Join-Path $buildRoot "libaibou_jolt.so"
    if (-not (Test-Path $builtLibrary)) {
        throw "CMake did not produce libaibou_jolt.so for '$Target'."
    }
    $dest = Join-Path $outputRoot "libaibou_jolt.so"
    Copy-Item $builtLibrary -Destination $dest -Force
    Write-BuildReceipt @($dest)
    exit 0
}

# browser-wasm (works on both Windows and Linux using the .NET Emscripten SDK pack)
$packsRoot = Find-DotNetPacksRoot
$sdkPack = Get-ChildItem -Path $packsRoot -Directory -Filter "Microsoft.NET.Runtime.Emscripten.*.Sdk.*" -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending | Select-Object -First 1
$sdkVersionDir = Get-ChildItem -Path $sdkPack.FullName -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
$packParts = $sdkPack.Name -split "\.Sdk\."
$emscriptenVersion = $packParts[0] -replace "^Microsoft\.NET\.Runtime\.Emscripten\.", ""
$ridSuffix = $packParts[1]
$sdkTools = Join-Path $sdkVersionDir.FullName "tools"
$emscripten = Join-Path $sdkTools "emscripten"
$nodePackDir = Join-Path $packsRoot "Microsoft.NET.Runtime.Emscripten.$emscriptenVersion.Node.$ridSuffix" $sdkVersionDir.Name "tools" "bin"
$pythonPackDir = Join-Path $packsRoot "Microsoft.NET.Runtime.Emscripten.$emscriptenVersion.Python.$ridSuffix" $sdkVersionDir.Name "tools"
$cacheDir = Join-Path $packsRoot "Microsoft.NET.Runtime.Emscripten.$emscriptenVersion.Cache.$ridSuffix" $sdkVersionDir.Name "tools" "emscripten" "cache"

$emcmake = if ($IsWindows) { Join-Path $emscripten "emcmake.bat" } else { Join-Path $emscripten "emcmake" }
$nodeExe = if ($IsWindows) { Join-Path $nodePackDir "node.exe" } else { Join-Path $nodePackDir "node" }
$pythonExe = if ($IsWindows) {
    Join-Path $pythonPackDir "python.exe"
} else {
    $bundledPy = Join-Path $pythonPackDir "bin" "python3"
    if (Test-Path $bundledPy) { $bundledPy } else { (Get-Command python3 -ErrorAction Stop).Source }
}

if (-not (Test-Path $emcmake) -or -not (Test-Path $nodeExe) -or -not (Test-Path $pythonExe)) {
    throw "The .NET Emscripten SDK pack under '$packsRoot' is missing emcmake, Node.js, or Python."
}

$emConfig = @"
LLVM_ROOT = r'$(Join-Path $sdkTools "bin")'
BINARYEN_ROOT = r'$sdkTools'
EMSCRIPTEN_ROOT = r'$emscripten'
NODE_JS = r'$nodeExe'
CACHE = r'$cacheDir'
FROZEN_CACHE = True
"@
$emConfigPath = Join-Path $outputRoot ".emscripten"
Set-Content -Path $emConfigPath -Value $emConfig -Encoding Ascii
$env:EM_CONFIG = $emConfigPath
$env:EMSDK_PYTHON = $pythonExe
$pathSep = [IO.Path]::PathSeparator
$env:PATH = "$emscripten$pathSep$(Join-Path $sdkTools 'bin')$pathSep$nodePackDir$pathSep$pythonPackDir$pathSep$env:PATH"

$cmakeArgs += "-DCMAKE_POLICY_VERSION_MINIMUM=3.5"
& $emcmake cmake @cmakeArgs
if ($LASTEXITCODE -ne 0) {
    throw "Emscripten CMake configuration failed with exit code $LASTEXITCODE."
}

& cmake --build $buildRoot --target aibou_jolt --parallel $parallelJobs
if ($LASTEXITCODE -ne 0) {
    throw "The browser-WASM Jolt native build failed with exit code $LASTEXITCODE."
}

$builtArchive = Join-Path $buildRoot "libaibou_jolt.a"
$joltArchive = Join-Path $buildRoot "_deps" "joltphysics-build" "libJolt.a"
if (-not (Test-Path $builtArchive) -or -not (Test-Path $joltArchive)) {
    throw "CMake did not produce both libaibou_jolt.a and libJolt.a."
}
$destAibou = Join-Path $outputRoot "libaibou_jolt.a"
$destJolt = Join-Path $outputRoot "libJolt.a"
Copy-Item $builtArchive -Destination $destAibou -Force
Copy-Item $joltArchive -Destination $destJolt -Force
Write-BuildReceipt @($destAibou, $destJolt)

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('windows', 'linux', 'browser')]
    [string] $Platform,

    [Parameter(Mandatory)]
    [ValidateSet('D3D12', 'Vulkan', 'WebGPU')]
    [string] $Backend,

    [Parameter(Mandatory)]
    [string] $PackageFeed,

    [Parameter(Mandatory)]
    [string] $FixtureRoot,

    [string] $DependencySource = 'https://api.nuget.org/v3/index.json',
    [string] $RuntimeIdentifier,
    [string] $DxcPath,
    [string] $NagaPath,
    [switch] $SurfaceReplay,
    [switch] $SurfaceReplayQuick,
    [switch] $PhysicalAcceptance,
    [switch] $StandardAcceptance
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (($Platform -eq 'browser') -ne ($Backend -eq 'WebGPU') -or
    ($Platform -eq 'linux' -and $Backend -ne 'Vulkan')) {
    throw "Unsupported platform/backend pair: $Platform / $Backend."
}
if ($Platform -eq 'windows' -and $Backend -notin @('D3D12', 'Vulkan')) {
    throw "Windows package replay supports D3D12 or Vulkan, not $Backend."
}
if ($PhysicalAcceptance) {
    if ($Platform -ne 'windows' -or $Backend -notin @('D3D12', 'Vulkan')) {
        throw '-PhysicalAcceptance requires the Windows D3D12 or Vulkan backend.'
    }
    $SurfaceReplay = $true
    if ($SurfaceReplayQuick) {
        throw '-PhysicalAcceptance requires the trimmed and NativeAOT publish paths; omit -SurfaceReplayQuick.'
    }
}
if ($SurfaceReplayQuick -and !$SurfaceReplay) {
    throw '-SurfaceReplayQuick requires -SurfaceReplay.'
}
if ($SurfaceReplay -and $Platform -eq 'browser') {
    throw '-SurfaceReplay is a native D3D12/Vulkan fixture; use the regular browser package replay.'
}
if ($StandardAcceptance -and ($SurfaceReplay -or $SurfaceReplayQuick -or $PhysicalAcceptance)) {
    throw '-StandardAcceptance cannot be combined with a surface or physical acceptance mode.'
}

$hostArchitecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
$defaultRidArchitecture = if ($hostArchitecture -eq 'arm64') { 'arm64' } else { 'x64' }
if ([string]::IsNullOrWhiteSpace($RuntimeIdentifier)) {
    $RuntimeIdentifier = switch ($Platform) {
        'windows' { "win-$defaultRidArchitecture" }
        'linux' { "linux-$defaultRidArchitecture" }
        'browser' { 'browser-wasm' }
    }
}
$allowedRuntimeIdentifiers = switch ($Platform) {
    'windows' { @('win-x64', 'win-arm64') }
    'linux' { @('linux-x64', 'linux-arm64') }
    'browser' { @('browser-wasm') }
}
if ($RuntimeIdentifier -notin $allowedRuntimeIdentifiers) {
    throw "RuntimeIdentifier '$RuntimeIdentifier' is not valid for platform '$Platform'."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$feedPath = (Resolve-Path $PackageFeed).Path
$fixturePath = [IO.Path]::GetFullPath($FixtureRoot)
$repoPrefix = $repoRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
if ($fixturePath.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase) -or
    $fixturePath.Equals($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw "FixtureRoot must be outside the checkout: $fixturePath"
}
New-Item -ItemType Directory -Force -Path $fixturePath | Out-Null

if ([string]::IsNullOrWhiteSpace($DxcPath)) {
    $DxcCommand = Get-Command dxc, dxc.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($DxcCommand) {
        $DxcPath = $DxcCommand.Source
    }
}
if ([string]::IsNullOrWhiteSpace($NagaPath)) {
    $NagaCommand = Get-Command naga, naga.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($NagaCommand) {
        $NagaPath = $NagaCommand.Source
    }
}
if ([string]::IsNullOrWhiteSpace($DxcPath) -or !(Test-Path $DxcPath)) {
    throw 'DXC is required to cook the real package fixture. Pass -DxcPath or add dxc to PATH.'
}
if ($Platform -eq 'browser' -and
    ([string]::IsNullOrWhiteSpace($NagaPath) -or !(Test-Path $NagaPath))) {
    throw 'Naga is required to semantically validate the WebGPU package. Pass -NagaPath or add naga to PATH.'
}

$sdkPackage = Get-ChildItem -Path $feedPath -File -Filter 'Aibou.Sdk.*.nupkg' |
    Sort-Object Name -Descending |
    Select-Object -First 1
if (!$sdkPackage) {
    throw "No packed Aibou.Sdk package was found in $feedPath."
}
$version = $sdkPackage.BaseName -replace '^Aibou\.Sdk\.', ''
$toolPackage = Get-ChildItem -Path $feedPath -File -Filter "Aibou.Tool.$version.nupkg" |
    Select-Object -First 1
if (!$toolPackage) {
    throw "Aibou.Tool $version is required in $feedPath."
}
$templatePackage = Get-ChildItem -Path $feedPath -File -Filter "Aibou.Templates.$version.nupkg" |
    Select-Object -First 1
if (!$templatePackage) {
    throw "Aibou.Templates $version is required in $feedPath."
}

$env:NUGET_PACKAGES = Join-Path $fixturePath 'nuget-cache'
$env:DOTNET_CLI_HOME = Join-Path $fixturePath '.dotnet'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $fixturePath 'nuget-http-cache'
$env:AIBOU_DXC_PATH = [IO.Path]::GetFullPath($DxcPath)
if ($NagaPath) {
    $env:AIBOU_NAGA_EXECUTABLE = [IO.Path]::GetFullPath($NagaPath)
}

function Invoke-Checked {
    param(
        [Parameter(Mandatory)][string] $FilePath,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $ArgumentList,
        [Parameter(Mandatory)][string] $WorkingDirectory
    )
    Push-Location $WorkingDirectory
    try {
        & $FilePath @ArgumentList | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "'$FilePath $($ArgumentList -join ' ')' failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

function Invoke-Capture {
    param(
        [Parameter(Mandatory)][string] $FilePath,
        [Parameter(Mandatory)][string[]] $ArgumentList,
        [Parameter(Mandatory)][string] $WorkingDirectory
    )
    Push-Location $WorkingDirectory
    try {
        $output = & $FilePath @ArgumentList 2>&1 | Out-String
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output }
    }
    finally {
        Pop-Location
    }
}

function Invoke-PackageReplay {
    param(
        [Parameter(Mandatory)][string] $PublishDirectory,
        [Parameter(Mandatory)][string] $ResultPath,
        [Parameter(Mandatory)][string] $Scenario,
        [switch] $UseAppHost
    )
    $contentRoot = Join-Path $PublishDirectory 'Content'
    $contentManifest = Join-Path $contentRoot 'manifest.json'
    $pakFiles = Get-ChildItem -Path $contentRoot -Recurse -File -Filter '*.pak' -ErrorAction SilentlyContinue
    if (!(Test-Path $contentManifest) -or !$pakFiles) {
        throw "$Scenario publish omitted its cooked content manifest or pak: $contentRoot"
    }
    $compilerFiles = Get-ChildItem -Path $PublishDirectory -Recurse -File |
        Where-Object { $_.Name -match '^(dxc|(?:lib)?dxcompiler|(?:lib)?dxil)(\.|$)' }
    if ($compilerFiles) {
        throw "$Scenario publish contains compiler files: $($compilerFiles.FullName -join ', ')"
    }

    $executableName = if ($IsWindows) { 'NativeReplay.exe' } else { 'NativeReplay' }
    $executable = Join-Path $PublishDirectory $executableName
    if (!(Test-Path $executable)) {
        throw "$Scenario publish has no runnable apphost at $executable."
    }

    $oldPath = $env:PATH
    $oldDxc = $env:AIBOU_DXC_PATH
    $oldNaga = $env:AIBOU_NAGA_EXECUTABLE
    $compilerDirectories = @(
        (Split-Path $DxcPath -Parent)
        if ($NagaPath) { Split-Path $NagaPath -Parent }
    ) | Where-Object { $_ } | ForEach-Object { $_.TrimEnd('\', '/') }
    $runtimeHost = (Get-Command dotnet -ErrorAction Stop).Source
    $env:AIBOU_DXC_PATH = Join-Path $fixturePath 'compiler-must-not-exist'
    $env:AIBOU_NAGA_EXECUTABLE = Join-Path $fixturePath 'validator-must-not-exist'
    $pathParts = foreach ($pathEntry in ($oldPath -split [IO.Path]::PathSeparator)) {
        if (!$pathEntry) { continue }
        $normalizedPath = $pathEntry.TrimEnd('\', '/')
        $isCompilerDirectory = $false
        foreach ($compilerDirectory in $compilerDirectories) {
            if ($normalizedPath -ieq $compilerDirectory) {
                $isCompilerDirectory = $true
                break
            }
        }
        if (!$isCompilerDirectory -and $pathEntry -notmatch '(?i)(^|[\\/])(dxc|naga)([\\/]|$)') {
            $pathEntry
        }
    }
    $env:PATH = $pathParts -join [IO.Path]::PathSeparator
    $env:AIBOU_REPLAY_RESULT = $ResultPath
    try {
        if (Get-Command dxc, dxc.exe, naga, naga.exe -ErrorAction SilentlyContinue) {
            throw 'The runtime PATH still exposes a shader compiler or validator.'
        }
        $runtimeAssembly = Join-Path $PublishDirectory 'NativeReplay.dll'
        if (!$UseAppHost -and (Test-Path $runtimeAssembly)) {
            Invoke-Checked -FilePath $runtimeHost -ArgumentList @($runtimeAssembly) -WorkingDirectory $PublishDirectory
        }
        else {
            Invoke-Checked -FilePath $executable -ArgumentList @() -WorkingDirectory $PublishDirectory
        }
    }
    finally {
        $env:PATH = $oldPath
        $env:AIBOU_DXC_PATH = $oldDxc
        $env:AIBOU_NAGA_EXECUTABLE = $oldNaga
        Remove-Item Env:AIBOU_REPLAY_RESULT -ErrorAction SilentlyContinue
    }

    if (!(Test-Path $ResultPath)) {
        throw "$Scenario replay did not emit its observed replay result."
    }
    $result = Get-Content -Raw $ResultPath | ConvertFrom-Json
    if ($result.backend -notmatch 'D3D12|Direct3D 12|Vulkan' -or $result.pipelineCount -lt 1) {
        throw "$Scenario did not create a real graphics pipeline: $($result | ConvertTo-Json -Compress)"
    }
    if ($PhysicalAcceptance) {
        $requiredPhysicalProperties = @(
            'physicalHdrMeanBeforeEdit', 'physicalHdrMeanAfterEdit',
            'physicalHdrPeakBeforeEdit', 'physicalHdrPeakAfterEdit',
            'physicalPipelineCountBeforeEdit', 'physicalPipelineCountAfterEdit', 'physicalVariantCount',
            'physicalStudioAreaLumaBefore', 'physicalStudioAreaLumaAfter',
            'physicalStudioAreaDelta', 'physicalStudioAreaMaskLeak',
            'physicalStudioSpotDelta', 'physicalStudioCookieDelta', 'physicalStudioSpotMaskLeak',
            'physicalStudioWildcardDelta', 'physicalStudioEditLumaBefore',
            'physicalStudioEditLumaAfter', 'physicalStudioEditDelta',
            'physicalStudioPipelineCountBeforeEdit', 'physicalStudioPipelineCountAfterEdit',
            'physicalStudioVariantCount', 'physicalStudioCapture',
            'physicalDynamicLightingStatus', 'physicalDynamicLightingRedPixelRed',
            'physicalDynamicLightingRedPixelGreen', 'physicalDynamicLightingRedPixelBlue',
            'physicalDynamicLightingGreenPixelRed', 'physicalDynamicLightingGreenPixelGreen',
            'physicalDynamicLightingGreenPixelBlue', 'physicalDynamicLightingPixelDelta',
            'physicalAtmosphereStatus', 'physicalAtmosphereMetadataEnabled',
            'physicalTemporalRenderWidth', 'physicalTemporalOutputWidth', 'physicalDenoisedCenter',
            'physicalPrincipledDelta',
            'physicalAtmosphereEnabled', 'physicalAtmospherePass',
            'physicalAtmosphereDaySkyLuma', 'physicalAtmosphereNightSkyLuma',
            'physicalAtmosphereDayNightRatio', 'physicalAtmosphereCapture',
            'physicalRayCpuStatus', 'physicalRayCpuInitialDistance', 'physicalRayCpuMovedDistance',
            'physicalRayCpuAlphaRejected', 'physicalRayHardwareStatus',
            'physicalRayHardwareUnavailableReason', 'physicalPathTracingCpuStatus',
            'physicalPathTracingCpuCheckpointResumed',
            'physicalPathTracingCpuLinearRgbEnergyRed', 'physicalPathTracingCpuLinearRgbEnergyGreen',
            'physicalPathTracingCpuLinearRgbEnergyBlue', 'physicalPathTracingGpuStatus',
            'physicalPathTracingGpuUnavailableReason'
        )
        $missingPhysicalProperties = @(
            $requiredPhysicalProperties | Where-Object { !$result.PSObject.Properties[$_] }
        )
        if ($missingPhysicalProperties.Count -gt 0) {
            throw "$Scenario omitted physical acceptance JSON fields: $($missingPhysicalProperties -join ', ')."
        }
        $numericPhysicalProperties = @(
            'physicalHdrMeanBeforeEdit', 'physicalHdrMeanAfterEdit',
            'physicalHdrPeakBeforeEdit', 'physicalHdrPeakAfterEdit',
            'physicalPipelineCountBeforeEdit', 'physicalPipelineCountAfterEdit', 'physicalVariantCount',
            'physicalStudioAreaLumaBefore', 'physicalStudioAreaLumaAfter',
            'physicalStudioAreaDelta', 'physicalStudioAreaMaskLeak',
            'physicalStudioSpotDelta', 'physicalStudioCookieDelta', 'physicalStudioSpotMaskLeak',
            'physicalStudioWildcardDelta', 'physicalStudioEditLumaBefore',
            'physicalStudioEditLumaAfter', 'physicalStudioEditDelta',
            'physicalStudioPipelineCountBeforeEdit', 'physicalStudioPipelineCountAfterEdit',
            'physicalStudioVariantCount', 'physicalDynamicLightingRedPixelRed',
            'physicalDynamicLightingRedPixelGreen', 'physicalDynamicLightingRedPixelBlue',
            'physicalDynamicLightingGreenPixelRed', 'physicalDynamicLightingGreenPixelGreen',
            'physicalDynamicLightingGreenPixelBlue', 'physicalDynamicLightingPixelDelta',
            'physicalAtmosphereDaySkyLuma', 'physicalAtmosphereNightSkyLuma',
            'physicalAtmosphereDayNightRatio',
            'physicalRayCpuInitialDistance', 'physicalRayCpuMovedDistance',
            'physicalPathTracingCpuLinearRgbEnergyRed', 'physicalPathTracingCpuLinearRgbEnergyGreen',
            'physicalPathTracingCpuLinearRgbEnergyBlue'
        )
        foreach ($property in $numericPhysicalProperties) {
            $value = $result.$property
            if (($value -isnot [double] -and $value -isnot [long] -and $value -isnot [int]) -or
                ![double]::IsFinite([double]$value)) {
                throw "$Scenario physical acceptance JSON field '$property' is not a finite number."
            }
        }
        if ($result.physicalHdrPeakBeforeEdit -le 1 -or
            $result.physicalHdrPeakAfterEdit -le 1 -or
            [Math]::Abs($result.physicalHdrMeanAfterEdit - $result.physicalHdrMeanBeforeEdit) -lt 0.01 -or
            $result.physicalPipelineCountBeforeEdit -ne $result.physicalPipelineCountAfterEdit -or
            $result.physicalVariantCount -lt 1 -or
            $result.physicalStudioPipelineCountBeforeEdit -ne $result.physicalStudioPipelineCountAfterEdit -or
            $result.physicalStudioVariantCount -ne $result.physicalVariantCount -or
            $result.physicalStudioAreaDelta -lt 0.01 -or
            $result.physicalStudioAreaMaskLeak -gt 0.01 -or
            $result.physicalStudioSpotDelta -lt 0.01 -or
            $result.physicalStudioCookieDelta -lt 0.01 -or
            $result.physicalStudioSpotMaskLeak -gt 0.01 -or
            $result.physicalStudioWildcardDelta -lt 0.01 -or
            $result.physicalStudioEditDelta -lt 0.01 -or
            $result.physicalStudioCapture -ne 'pre-exposure HDR HALF pixels' -or
            $result.physicalDynamicLightingStatus -ne 'passed' -or
            $result.physicalDynamicLightingRedPixelRed -le ($result.physicalDynamicLightingRedPixelGreen + 8) -or
            $result.physicalDynamicLightingGreenPixelGreen -le ($result.physicalDynamicLightingGreenPixelRed + 8) -or
            $result.physicalDynamicLightingPixelDelta -le 16 -or
            $result.physicalTemporalRenderWidth -le 0 -or
            $result.physicalTemporalRenderWidth -ge $result.physicalTemporalOutputWidth -or
            $result.physicalDenoisedCenter -le 0 -or
            $result.physicalPrincipledDelta -le 0.01 -or
            $result.physicalAtmosphereStatus -ne 'passed' -or
            !$result.physicalAtmosphereMetadataEnabled -or
            !$result.physicalAtmosphereEnabled -or
            !$result.physicalAtmospherePass -or
            $result.physicalAtmosphereCapture -ne 'pre-exposure HDR HALF sky pixels' -or
            $result.physicalAtmosphereDaySkyLuma -le ($result.physicalAtmosphereNightSkyLuma + 0.001) -or
            $result.physicalAtmosphereDayNightRatio -le 1.1 -or
            $result.physicalRayCpuStatus -ne 'passed' -or
            [Math]::Abs($result.physicalRayCpuInitialDistance - 2) -gt 0.0001 -or
            [Math]::Abs($result.physicalRayCpuMovedDistance - 3) -gt 0.0001 -or
            !$result.physicalRayCpuAlphaRejected -or
            $result.physicalRayHardwareStatus -notin @('passed', 'unavailable') -or
            ($result.physicalRayHardwareStatus -eq 'unavailable' -and
                [string]::IsNullOrWhiteSpace([string]$result.physicalRayHardwareUnavailableReason)) -or
            $result.physicalPathTracingCpuStatus -ne 'passed' -or
            !$result.physicalPathTracingCpuCheckpointResumed -or
            $result.physicalPathTracingCpuLinearRgbEnergyRed -le 0 -or
            $result.physicalPathTracingCpuLinearRgbEnergyGreen -le 0 -or
            $result.physicalPathTracingCpuLinearRgbEnergyBlue -le 0 -or
            $result.physicalPathTracingGpuStatus -notin @('passed', 'unavailable') -or
            ($result.physicalPathTracingGpuStatus -eq 'unavailable' -and
                [string]::IsNullOrWhiteSpace([string]$result.physicalPathTracingGpuUnavailableReason))) {
            throw "$Scenario physical acceptance JSON failed its R1-R8 evidence checks: $($result | ConvertTo-Json -Compress)"
        }
        if ($result.physicalRayHardwareStatus -eq 'passed') {
            foreach ($property in @('physicalRayHardwareInitialDistance', 'physicalRayHardwareMovedDistance')) {
                $value = $result.$property
                if (($value -isnot [double] -and $value -isnot [long] -and $value -isnot [int]) -or
                    ![double]::IsFinite([double]$value)) {
                    throw "$Scenario hardware ray field '$property' is not a finite number."
                }
            }
            if ([Math]::Abs($result.physicalRayHardwareInitialDistance - $result.physicalRayCpuInitialDistance) -gt 0.0001 -or
                [Math]::Abs($result.physicalRayHardwareMovedDistance - $result.physicalRayCpuMovedDistance) -gt 0.0001 -or
                !$result.physicalRayHardwareAlphaRejected -or
                ![string]::IsNullOrEmpty([string]$result.physicalRayHardwareUnavailableReason)) {
                throw "$Scenario physical acceptance JSON failed hardware/CPU ray parity checks: $($result | ConvertTo-Json -Compress)"
            }
        }
        elseif ($result.PSObject.Properties['physicalRayHardwareInitialDistance'] -or
            $result.PSObject.Properties['physicalRayHardwareMovedDistance'] -or
            $result.PSObject.Properties['physicalRayHardwareAlphaRejected']) {
            throw "$Scenario unavailable hardware ray evidence must not claim hardware query results."
        }
        if ($result.physicalPathTracingGpuStatus -eq 'passed') {
            foreach ($property in @(
                'physicalPathTracingGpuLinearRgbEnergyRed',
                'physicalPathTracingGpuLinearRgbEnergyGreen',
                'physicalPathTracingGpuLinearRgbEnergyBlue'
            )) {
                $value = $result.$property
                if (($value -isnot [double] -and $value -isnot [long] -and $value -isnot [int]) -or
                    ![double]::IsFinite([double]$value) -or [double]$value -le 0) {
                    throw "$Scenario GPU path-tracing field '$property' is not positive finite linear RGB energy."
                }
                $cpuProperty = $property.Replace('Gpu', 'Cpu')
                $expected = [double]$result.$cpuProperty
                if ([Math]::Abs([double]$value - $expected) -gt 0.01 * $expected) {
                    throw "$Scenario path tracing '$property' diverged from the CPU reference by more than 1%."
                }
            }
            if (!$result.PSObject.Properties['physicalPathTracingGpuCheckpointResumed'] -or
                !$result.physicalPathTracingGpuCheckpointResumed -or
                ![string]::IsNullOrEmpty([string]$result.physicalPathTracingGpuUnavailableReason)) {
                throw "$Scenario GPU path tracing did not preserve checkpoint-resume evidence."
            }
        }
        elseif ($result.PSObject.Properties['physicalPathTracingGpuCheckpointResumed'] -or
            $result.PSObject.Properties['physicalPathTracingGpuLinearRgbEnergyRed'] -or
            $result.PSObject.Properties['physicalPathTracingGpuLinearRgbEnergyGreen'] -or
            $result.PSObject.Properties['physicalPathTracingGpuLinearRgbEnergyBlue']) {
            throw "$Scenario unavailable GPU path tracing must not claim trace or checkpoint results."
        }
    }
    return $result
}

function Write-FeedConfiguration {
    $packedSource = [System.Security.SecurityElement]::Escape($feedPath)
    $externalSource = [System.Security.SecurityElement]::Escape($DependencySource)
    $config = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="aibou-packed" value="$packedSource" />
    <add key="dependencies" value="$externalSource" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="aibou-packed"><package pattern="Aibou.*" /></packageSource>
    <packageSource key="dependencies"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@
    Set-Content -Path (Join-Path $fixturePath 'NuGet.Config') -Value $config -Encoding utf8
    $props = @"
<Project>
  <PropertyGroup>
    <AibouDxcExecutable Condition="'`$(AIBOU_DXC_PATH)' != ''">`$(AIBOU_DXC_PATH)</AibouDxcExecutable>
    <AibouNagaExecutable Condition="'`$(AIBOU_NAGA_EXECUTABLE)' != ''">`$(AIBOU_NAGA_EXECUTABLE)</AibouNagaExecutable>
  </PropertyGroup>
</Project>
"@
    Set-Content -Path (Join-Path $fixturePath 'Directory.Build.props') -Value $props -Encoding utf8
}

Write-FeedConfiguration
$bootstrapRoot = Join-Path $fixturePath 'package-bootstrap'
New-Item -ItemType Directory -Force -Path $bootstrapRoot | Out-Null
$bootstrapProject = Join-Path $bootstrapRoot 'PackageBootstrap.csproj'
$bootstrapSource = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageDownload Include="Aibou.Sdk" Version="[$version]" /></ItemGroup>
</Project>
"@
Set-Content -Path $bootstrapProject -Value $bootstrapSource -Encoding utf8
Invoke-Checked -FilePath 'dotnet' -ArgumentList @('restore', $bootstrapProject) -WorkingDirectory $bootstrapRoot

$toolDirectory = Join-Path $fixturePath 'tools'
New-Item -ItemType Directory -Force -Path $toolDirectory | Out-Null
$toolExecutable = Join-Path $toolDirectory $(if ($IsWindows) { 'aibou.exe' } else { 'aibou' })
if (!(Test-Path $toolExecutable)) {
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @(
        'tool', 'install', 'Aibou.Tool', '--tool-path', $toolDirectory,
        '--version', $version, '--ignore-failed-sources'
    ) -WorkingDirectory $fixturePath
}

$sdkRoot = Join-Path (Join-Path $env:NUGET_PACKAGES 'aibou.sdk') $version.ToLowerInvariant()
$sdkNuspec = Get-ChildItem -Path $sdkRoot -File -Filter '*.nuspec' -ErrorAction SilentlyContinue |
    Select-Object -First 1
if (!$sdkNuspec) {
    throw "Aibou.Sdk was not installed into the isolated package cache: $sdkRoot"
}
if (!(Test-Path (Join-Path $sdkRoot 'tools/analyzers/Aibou.Analyzers.dll'))) {
    throw "The installed Aibou.Sdk is missing tools\analyzers\Aibou.Analyzers.dll: $sdkRoot"
}

$scenarioPrefix = "sdk-$Platform-$($Backend.ToLowerInvariant())"
$scenarioRoot = Join-Path (Join-Path $fixturePath 'artifacts') $scenarioPrefix
Remove-Item -LiteralPath $scenarioRoot -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $scenarioRoot | Out-Null
$fixtureSource = Join-Path $repoRoot 'tests/_packaged-sdk/Fixtures'
if (!$StandardAcceptance) {
    foreach ($libraryName in @('ShaderLibrary', 'M3ShaderLibrary')) {
        $libraryRoot = Join-Path $fixturePath $libraryName
        Remove-Item -LiteralPath $libraryRoot -Recurse -Force -ErrorAction SilentlyContinue
        Copy-Item -Path (Join-Path $fixtureSource $libraryName) -Destination $fixturePath -Recurse -Force
        Get-ChildItem -Path $libraryRoot -Recurse -File -Filter '*.csproj' |
            ForEach-Object {
                $text = Get-Content -Raw $_.FullName
                Set-Content -Path $_.FullName -Value $text.Replace('__AIBOU_VERSION__', $version) -Encoding utf8
            }
    }
}

if ($Platform -eq 'browser') {
    $env:ReplayPlatform = 'browser'
    $env:ReplayBackend = 'WebGPU'
    $templateRoot = Join-Path $fixturePath 'browser'
    Remove-Item -LiteralPath $templateRoot -Recurse -Force -ErrorAction SilentlyContinue
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @('new', 'install', $templatePackage.FullName) -WorkingDirectory $fixturePath
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @('new', 'aibou-jam', '--name', 'PackagedSdkReplay', '--output', $templateRoot) -WorkingDirectory $fixturePath

    $webProject = Join-Path $templateRoot 'Web/Web.csproj'
    $webProgram = Join-Path $templateRoot 'Web/Program.cs'
    if ($StandardAcceptance) {
        $standardProgramSource = @'
using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Audio.WebAudio;
using Aibou.Content;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Platform.Web;
using PackagedSdkReplay;

namespace Jam;

[SupportedOSPlatform("browser")]
public static partial class Program
{
    private static IAibouHost host = null!;
    private static RendererSubsystem renderer = null!;
    private static GameLoop loop = null!;
    private static readonly Game game = new();
#if AIBOU_PACKAGED
    private static byte[]? shaderArchive;
#endif
    private static WebBundleContentProvider? packages;

    public static void Main() { }

    [JSExport]
    public static Task<bool> IsPackaged()
    {
#if AIBOU_PACKAGED
        return Task.FromResult(true);
#else
        return Task.FromResult(false);
#endif
    }

    [JSExport]
    public static Task PrepareContent(byte[]? manifest)
    {
        if (manifest is null)
            throw new InvalidDataException("Packaged Standard replay is missing Content/manifest.json.");
        packages = new WebBundleContentProvider(
            manifest,
            "./Content/",
            static (url, expectedSha256, _) => WebPlatformInterop.FetchCachedBundleAsync(url, expectedSha256));
#if AIBOU_PACKAGED
        return ReadShaderArchiveAsync();
#else
        throw new InvalidDataException("Standard acceptance requires an installed, packaged SDK consumer.");
#endif
    }

#if AIBOU_PACKAGED
    private static async Task ReadShaderArchiveAsync()
    {
        await using Stream source = await packages!.OpenReadAsync("pak://Shaders/shaders.bin").ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer).ConfigureAwait(false);
        shaderArchive = buffer.ToArray();
    }
#endif

    [JSExport]
    public static Task Initialize(int width, int height)
    {
        var builder = AibouHostBuilder.Create()
            .UseWebGpuRHI(options =>
            {
                options.CanvasElementId = "game";
                options.InitialWidth = (uint)width;
                options.InitialHeight = (uint)height;
                options.Bridge = new BrowserWebGpuBridge();
            })
#if AIBOU_PACKAGED
            .UsePackagedShaderArchive(shaderArchive ?? throw new InvalidDataException("Packaged game is missing Shaders/shaders.bin."))
#endif
            .UseWebAudio(new BrowserWebAudioBridge())
            .AddContentSystem(options => options.ContentRoot = "/")
            .AddStandard3DRenderer(options =>
            {
                options.Width = (uint)width;
                options.Height = (uint)height;
                options.ClearColor = new Aibou.Core.Math.Color4(0.015f, 0.02f, 0.04f, 1);
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.MaxShadowedSpotLights = 0;
                options.MaxShadowedPointLights = 0;
                options.EnableRayQueries = false;
                options.EnablePathTracing = false;
                options.EnableRayTracedShadows = false;
                options.EnableRayTracedReflections = false;
            })
            .UseFrameMiddleware(sp => new GameLoop(game, sp));

        if (packages is not null)
        {
            WebBundleContentProvider provider = packages;
            builder.AddContentProvider(_ => provider);
        }
        host = builder.Build();
        host.Start();
        loop = host.Services.GetRequiredService<GameLoop>();
        renderer = host.Services.GetRequiredService<RendererSubsystem>();
        game.AttachRenderer(renderer);
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task LoadContent(byte[]? looseMaterial) =>
        looseMaterial is null
            ? game.LoadContentAsync(host.Services.GetRequiredService<IContentManager>(), "pak://")
            : throw new InvalidDataException("Packaged Standard replay unexpectedly received loose content.");

    [JSExport]
    public static void SetChangedLighting(bool changed) => game.SetChangedLighting(changed);

    [JSExport]
    public static void ResetFrameTimings() => StandardScene.ResetFrameSubmissionSamples();

    [JSExport]
    public static string GetFrameTimingsJson() => StandardScene.GetFrameSubmissionJson();

    [JSExport]
    public static string GetProfileJson()
    {
#if AIBOU_PACKAGED
        byte[] bytes = shaderArchive ?? throw new InvalidDataException("Packaged shader archive is missing.");
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", bytes);
        return StandardScene.GetProfileJson(renderer, archive, bytes.LongLength);
#else
        throw new InvalidOperationException("Standard acceptance requires packaged content.");
#endif
    }

    [JSExport]
    public static Task Frame(double delta, double move, bool pressed, int width, int height)
    {
        if (renderer.Options.Width != width || renderer.Options.Height != height)
            renderer.Resize((uint)width, (uint)height);
        loop.SetInput((float)move, pressed);
        long started = Stopwatch.GetTimestamp();
        host.Tick(delta);
        StandardScene.RecordFrameSubmission(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return Task.CompletedTask;
    }
}
'@
        Set-Content -Path $webProgram -Value $standardProgramSource -Encoding utf8
        Copy-Item -Path (Join-Path $fixtureSource 'StandardScene.cs') `
            -Destination (Join-Path $templateRoot 'StandardScene.cs') -Force
        Copy-Item -Path (Join-Path $fixtureSource 'StandardContent/Shaders.aiboushaders') `
            -Destination (Join-Path $templateRoot 'Content') -Force
        $webMainPath = Join-Path $templateRoot 'Web/wwwroot/main.js'
        $webMainText = Get-Content -Raw $webMainPath
        $exportsLine = 'const { Jam } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);'
        if (!$webMainText.Contains($exportsLine)) {
            throw 'The installed Web template does not expose the expected assembly-export initialization point.'
        }
        $webMainText = $webMainText.Replace(
            $exportsLine,
            $exportsLine + [Environment]::NewLine + '    window.aibouStandard = Jam.Program;')
        Set-Content -Path $webMainPath -Value $webMainText -Encoding utf8
        $gameSource = @'
using Aibou.Content;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using PackagedSdkReplay;

namespace Jam;

public sealed class Game
{
    private RendererSubsystem? _renderer;

    public const string Title = "R12 Standard packaged scene";
    public static readonly Aibou.Core.Math.Color4 CornflowerBlue = new(0.015f, 0.02f, 0.04f, 1);

    public void AttachRenderer(RendererSubsystem renderer) => _renderer = renderer;

    public Task LoadContentAsync(IContentManager content, string root)
    {
        StandardScene.Initialize(
            _renderer ?? throw new InvalidOperationException("Standard renderer was not attached."),
            content);
        return Task.CompletedTask;
    }

    public void Update(float dt, float move, bool jump) { }
    public void Draw(UiOverlayPass ui, IContentManager content, int width, int height) { }
    public void SetChangedLighting(bool changed) => StandardScene.SetChangedLighting(changed);
}
'@
        Set-Content -Path (Join-Path $templateRoot 'Game.cs') -Value $gameSource -Encoding utf8
    }
    if (!$StandardAcceptance) {
        $webProjectText = Get-Content -Raw $webProject
        if ($webProjectText -notmatch 'ShaderLibrary.csproj') {
            $webProjectText = $webProjectText.Replace(
                '</Project>',
                '  <ItemGroup><ProjectReference Include="../../ShaderLibrary/ShaderLibrary.csproj" /></ItemGroup>' + [Environment]::NewLine + '</Project>')
            Set-Content -Path $webProject -Value $webProjectText -Encoding utf8
        }
        $webProgramText = Get-Content -Raw $webProgram
        if ($webProgramText -notmatch 'GetPackagedVariantCount') {
            $webProgramText = $webProgramText.Replace(
                'public static void Main() { }',
                @'
public static void Main() { }

#if AIBOU_PACKAGED
    [JSExport]
    public static int GetPackagedVariantCount() =>
        ShaderVariantArchive.Open("wgsl", shaderArchive ?? throw new InvalidDataException("Missing shader archive.")).VariantIdentities.Count;

    [JSExport]
    public static int GetPackagedArchiveBytes() => shaderArchive?.Length ?? 0;
#endif
'@)
        Set-Content -Path $webProgram -Value $webProgramText -Encoding utf8
    }
    $webMainPath = Join-Path $templateRoot 'Web/wwwroot/main.js'
    $webMainText = Get-Content -Raw $webMainPath
    if (!$StandardAcceptance -and $webMainText -notmatch 'aibouReleaseMetrics') {
        $webMainText = $webMainText.Replace(
            'await gpu.warmupPipelines(() => Jam.Program.Initialize(canvas.width, canvas.height));',
            @'
await gpu.warmupPipelines(() => Jam.Program.Initialize(canvas.width, canvas.height));
window.aibouReleaseMetrics = {
    variantCount: Jam.Program.GetPackagedVariantCount(),
    archiveBytes: Jam.Program.GetPackagedArchiveBytes(),
    cookMilliseconds: Number(new URLSearchParams(location.search).get('cookMilliseconds')),
};
'@)
        Set-Content -Path $webMainPath -Value $webMainText -Encoding utf8
    }
    $gameSource = @'
using System.Numerics;
using Aibou.Content;
using Aibou.Core.Math;
using Aibou.Rendering.Passes;

namespace Jam;

public sealed class Game
{
    public const string Title = "PackagedSdkReplay";
    public static readonly Color4 CornflowerBlue = new(0.2f, 0.3f, 0.5f);
    public Task LoadContentAsync(IContentManager content, string root) => Task.CompletedTask;
    public void Update(float dt, float move, bool jump) { }
    public void Draw(UiOverlayPass ui, IContentManager content, int width, int height) =>
        ui.DrawRect(new Vector2(8, 8), new Vector2(48, 48), new Color4(0.1f, 0.8f, 0.3f, 1f));
}
'@
    Set-Content -Path (Join-Path $templateRoot 'Game.cs') -Value $gameSource -Encoding utf8
    Get-ChildItem -Path (Join-Path $templateRoot 'Content') -File -ErrorAction SilentlyContinue |
        Remove-Item -Force
    Copy-Item -Path (Join-Path $fixtureSource 'Content/Shaders.aiboushaders') `
        -Destination (Join-Path $templateRoot 'Content') -Force
    }

    $rid = $RuntimeIdentifier
    $webArtifacts = Join-Path $scenarioRoot 'paths'
    New-Item -ItemType Directory -Force -Path $webArtifacts | Out-Null
    $directCook = Join-Path $webArtifacts 'direct-cook'
    $cookArgs = @('cook', '--project', $webProject, '--configuration', 'Release', '--rid', $rid, '--force')
    $webCookTimer = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Checked -FilePath $toolExecutable -ArgumentList $cookArgs -WorkingDirectory $templateRoot
    $webCookTimer.Stop()
    $cookOutputArguments = @(
        'msbuild', $webProject, '-getProperty:AibouCookOutput',
        '-p:Configuration=Release', "-p:RuntimeIdentifier=$rid", '-nologo'
    )
    $cookOutputText = Invoke-Capture -FilePath 'dotnet' -ArgumentList $cookOutputArguments -WorkingDirectory $templateRoot
    if ($cookOutputText.ExitCode -ne 0) { throw $cookOutputText.Output }
    $cookOutput = [IO.Path]::GetFullPath($cookOutputText.Output.Trim(), (Split-Path $webProject -Parent))
    Copy-Item -Path (Join-Path $cookOutput 'package') -Destination $directCook -Recurse -Force
    $toolDll = Join-Path $sdkRoot 'tools/cooker/Aibou.Cooker.dll'
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @($toolDll, 'verify-package', '--package', $directCook) -WorkingDirectory $templateRoot

    $normalPublish = Join-Path $webArtifacts 'normal-publish'
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @(
        'publish', $webProject, '-c', 'Release', '-r', $rid, '-o', $normalPublish,
        '-p:AibouPublishAot=true', '-p:RunAOTCompilation=true'
    ) -WorkingDirectory $templateRoot
    $noBuildPublish = Join-Path $webArtifacts 'no-build-publish'
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @(
        'publish', $webProject, '-c', 'Release', '-r', $rid, '--no-build', '-o', $noBuildPublish,
        '-p:AibouPublishAot=true', '-p:RunAOTCompilation=true'
    ) -WorkingDirectory $templateRoot
    $trimmedPublish = Join-Path $webArtifacts 'trimmed-publish'
    # The interpreter needs IL bodies that the preceding AOT publish can strip.
    Invoke-Checked -FilePath 'dotnet' -ArgumentList @(
        'publish', $webProject, '-c', 'Release', '-r', $rid, '-o', $trimmedPublish,
        '-p:AibouPublishAot=false', '-p:RunAOTCompilation=false', '-p:PublishTrimmed=true',
        '-p:IntermediateOutputPath=obj\Release\trimmed\'
    ) -WorkingDirectory $templateRoot

    foreach ($publish in @($normalPublish, $noBuildPublish, $trimmedPublish)) {
        $contentRoot = Join-Path $publish 'wwwroot/Content'
        if (!(Test-Path (Join-Path $contentRoot 'manifest.json')) -or
            !(Get-ChildItem -Path $contentRoot -Recurse -File -Filter '*.pak' -ErrorAction SilentlyContinue)) {
            throw "Browser publish omitted its cooked WebGPU package: $publish"
        }
        if (Get-ChildItem -Path $publish -Recurse -File -Filter '*dxc*' -ErrorAction SilentlyContinue) {
            throw "Browser publish includes DXC: $publish"
        }
    }

    $browserReplay = Join-Path $repoRoot 'tests/_packaged-sdk/Fixtures/browser-replay.mjs'
    $browserProbeRoot = Join-Path $fixturePath 'artifacts/browser-fixtures'
    Remove-Item -LiteralPath $browserProbeRoot -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $browserProbeRoot | Out-Null
    foreach ($pathName in @('normal-publish', 'no-build-publish', 'trimmed-publish')) {
        $publish = Join-Path $webArtifacts $pathName
        $resultPath = if ($pathName -eq 'normal-publish') {
            Join-Path $browserProbeRoot 'verify.json'
        } else {
            Join-Path $webArtifacts "$pathName-replay.json"
        }
        $browserArguments = @(
            $browserReplay, $publish, $resultPath, $fixturePath,
            ([Math]::Round($webCookTimer.Elapsed.TotalMilliseconds, 3).ToString([Globalization.CultureInfo]::InvariantCulture))
        )
        if ($StandardAcceptance) {
            $browserArguments += 'standard'
        }
        Invoke-Checked -FilePath 'node' -ArgumentList $browserArguments -WorkingDirectory $fixturePath
    }

    if ($StandardAcceptance) {
        $standardReplays = @(
            Get-Content -Raw (Join-Path $browserProbeRoot 'verify.json') | ConvertFrom-Json
            Get-Content -Raw (Join-Path $webArtifacts 'no-build-publish-replay.json') | ConvertFrom-Json
            Get-Content -Raw (Join-Path $webArtifacts 'trimmed-publish-replay.json') | ConvertFrom-Json
        )
        foreach ($replay in $standardReplays) {
            if ($replay.id -ne 'r12-standard' -or
                $replay.status -ne 'passed' -or
                $replay.details.profile.sceneId -ne 'r12-standard-light-probe-v1' -or
                $replay.metrics.frameTiming.frameCount -ne 60) {
                throw "Browser Standard publish omitted shared-scene evidence: $($replay | ConvertTo-Json -Compress)"
            }
        }
        $standardSummary = [ordered]@{
            formatVersion = 1
            id = 'r12-standard'
            platform = $Platform
            backend = $Backend
            packageVersion = $version
            paths = @('direct-cook', 'normal-publish', 'no-build-publish', 'trimmed-publish')
            status = 'passed'
            replays = $standardReplays
        }
        Set-Content -Path (Join-Path $scenarioRoot 'standard-summary.json') `
            -Value ($standardSummary | ConvertTo-Json -Depth 16) -Encoding utf8
        Write-Host "Installed browser package R12 Standard acceptance passed: $scenarioPrefix"
        return
    }

    Write-Host "Installed SDK browser/WebGPU package harness passed: $scenarioPrefix"
    return
}

$nativeRoot = Join-Path $fixturePath 'native'
Remove-Item -LiteralPath $nativeRoot -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $nativeRoot | Out-Null
if ($StandardAcceptance) {
    Copy-Item -Path (Join-Path $fixtureSource 'StandardReplay.csproj') `
        -Destination (Join-Path $nativeRoot 'NativeReplay.csproj') -Force
    Copy-Item -Path (Join-Path $fixtureSource 'StandardReplay.cs') `
        -Destination (Join-Path $nativeRoot 'Program.cs') -Force
    Copy-Item -Path (Join-Path $fixtureSource 'StandardScene.cs') `
        -Destination (Join-Path $nativeRoot 'StandardScene.cs') -Force
    Copy-Item -Path (Join-Path $fixtureSource 'StandardContent') `
        -Destination (Join-Path $nativeRoot 'Content') -Recurse -Force
}
else {
    Copy-Item -Path (Join-Path $fixtureSource 'NativeReplay.csproj') `
        -Destination (Join-Path $nativeRoot 'NativeReplay.csproj') -Force
}
if ($SurfaceReplay) {
    Copy-Item -Path (Join-Path $fixtureSource 'SurfaceReplay.cs') -Destination (Join-Path $nativeRoot 'Program.cs')
    Copy-Item -Path (Join-Path $fixtureSource 'SurfaceContent') -Destination (Join-Path $nativeRoot 'Content') -Recurse
    if ($PhysicalAcceptance) {
        $shaderConfigurationPath = Join-Path $nativeRoot 'Content\Shaders.aiboushaders'
        $shaderConfiguration = Get-Content -Raw $shaderConfigurationPath | ConvertFrom-Json
        if (!$shaderConfiguration.renderer) {
            throw "Physical acceptance requires a renderer profile in $shaderConfigurationPath."
        }
        $shaderConfiguration.renderer.enableSky = $true
        $shaderConfiguration.renderer | Add-Member -NotePropertyName enableTaa -NotePropertyValue $true -Force
        $shaderConfiguration.renderer | Add-Member -NotePropertyName enableAtmosphere -NotePropertyValue $true -Force
        $shaderConfiguration.renderer | Add-Member -NotePropertyName enableDynamicLighting -NotePropertyValue $true -Force
        $shaderConfiguration.renderer | Add-Member -NotePropertyName enableRayQueries -NotePropertyValue $true -Force
        $shaderConfiguration.renderer | Add-Member -NotePropertyName enablePathTracing -NotePropertyValue $true -Force
        Set-Content -Path $shaderConfigurationPath `
            -Value ($shaderConfiguration | ConvertTo-Json -Depth 8 -Compress) -Encoding utf8
    }
} elseif (!$StandardAcceptance) {
    Copy-Item -Path (Join-Path $fixtureSource 'NativeReplay.cs') -Destination (Join-Path $nativeRoot 'Program.cs') -Force
}
Get-ChildItem -Path $nativeRoot -Recurse -File -Include '*.csproj' |
    ForEach-Object {
        $text = Get-Content -Raw $_.FullName
        Set-Content -Path $_.FullName -Value $text.Replace('__AIBOU_VERSION__', $version) -Encoding utf8
    }
$nativeProject = Join-Path $nativeRoot 'NativeReplay.csproj'
$rid = $RuntimeIdentifier
$replayPlatform = if ($Platform -eq 'linux') { 'linux' } else { 'windows' }
$replaySurface = $SurfaceReplay.ToString().ToLowerInvariant()
$env:ReplayPlatform = $replayPlatform
$env:ReplayBackend = $Backend
$env:ReplaySurface = $replaySurface
$baseProperties = @(
    "-p:ReplayPlatform=$replayPlatform",
    "-p:ReplayBackend=$Backend",
    "-p:ReplaySurface=$replaySurface"
)
if ($PhysicalAcceptance) {
    $baseProperties += '-p:ReplayPhysicalAcceptance=true'
}
$runtimeProperties = @("-p:RuntimeIdentifier=$rid") + $baseProperties

$directCookTimer = [Diagnostics.Stopwatch]::StartNew()
Invoke-Checked -FilePath $toolExecutable -ArgumentList @(
    'cook', '--project', $nativeProject, '--configuration', 'Release', '--rid', $rid, '--force'
) -WorkingDirectory $nativeRoot
$directCookTimer.Stop()
$cookOutputArguments = @(
    'msbuild', $nativeProject, '-getProperty:AibouCookOutput',
    '-p:Configuration=Release', "-p:RuntimeIdentifier=$rid"
) + $baseProperties + @('-nologo')
$cookOutputText = Invoke-Capture -FilePath 'dotnet' -ArgumentList $cookOutputArguments -WorkingDirectory $nativeRoot
if ($cookOutputText.ExitCode -ne 0) { throw $cookOutputText.Output }
$cookOutput = [IO.Path]::GetFullPath($cookOutputText.Output.Trim(), $nativeRoot)
$directCookRoot = Join-Path $scenarioRoot 'direct-cook'
Copy-Item -Path (Join-Path $cookOutput 'package') -Destination $directCookRoot -Recurse -Force
$cookerDll = Join-Path $sdkRoot 'tools/cooker/Aibou.Cooker.dll'
Invoke-Checked -FilePath 'dotnet' -ArgumentList @($cookerDll, 'verify-package', '--package', $directCookRoot) -WorkingDirectory $nativeRoot

$publishedResults = @()
$normalPublish = Join-Path $scenarioRoot 'normal-publish'
$publishArguments = @(
    'publish', $nativeProject, '-c', 'Release', '-r', $rid, '-o', $normalPublish
) + $runtimeProperties + @(
    '-p:AibouPublishAot=false', '-p:PublishAot=false', '-p:RunAOTCompilation=false',
    '-p:PublishTrimmed=false', '-p:AibouSelfContained=false', '-p:SelfContained=false'
)
Invoke-Checked -FilePath 'dotnet' -ArgumentList $publishArguments -WorkingDirectory $nativeRoot
$normalResult = Invoke-PackageReplay -PublishDirectory $normalPublish `
    -ResultPath (Join-Path $scenarioRoot 'normal-replay.json') -Scenario "$scenarioPrefix normal publish"
$publishedResults += $normalResult
if ($StandardAcceptance) {
    $timing = $normalResult.metrics.frameTiming
    $imageDifference = $normalResult.metrics.imageDifference
    $nonRayTracing = $normalResult.details.profile.nonRayTracing
    if ($normalResult.id -ne 'r12-standard' -or
        $normalResult.status -ne 'passed' -or
        $normalResult.details.profile.sceneId -ne 'r12-standard-light-probe-v1' -or
        !$normalResult.details.profile.packagedArchive -or
        $nonRayTracing.enableRayQueries -or
        $nonRayTracing.enablePathTracing -or
        $nonRayTracing.enableRayTracedShadows -or
        $nonRayTracing.enableRayTracedReflections -or
        $timing.frameCount -ne 60 -or
        ![double]::IsFinite([double]$timing.mean) -or
        ![double]::IsFinite([double]$timing.p95) -or
        $imageDifference.meanAbsoluteRgbDelta -lt 1 -or
        $imageDifference.changedPixelCount -lt 128) {
        throw "Installed package did not produce complete non-RT Standard evidence: $($normalResult | ConvertTo-Json -Compress)"
    }
    $standardSummary = [ordered]@{
        formatVersion = 1
        id = 'r12-standard'
        platform = $Platform
        backend = $Backend
        packageVersion = $version
        paths = @('direct-cook', 'normal-publish')
        status = 'passed'
        replay = $normalResult
    }
    Set-Content -Path (Join-Path $scenarioRoot 'standard-summary.json') `
        -Value ($standardSummary | ConvertTo-Json -Depth 12) -Encoding utf8
    Write-Host "Installed package R12 Standard acceptance passed: $($normalResult | ConvertTo-Json -Compress)"
    return
}
if ($SurfaceReplay -and $SurfaceReplayQuick) {
    Write-Host "Quick standard surface replay passed: $($normalResult | ConvertTo-Json -Compress)"
    return
}

$noBuildPublish = Join-Path $scenarioRoot 'no-build-publish'
$noBuildArguments = @(
    'publish', $nativeProject, '-c', 'Release', '-r', $rid, '--no-build', '-o', $noBuildPublish
) + $runtimeProperties + @(
    '-p:AibouPublishAot=false', '-p:PublishAot=false', '-p:RunAOTCompilation=false',
    '-p:PublishTrimmed=false', '-p:AibouSelfContained=false', '-p:SelfContained=false'
)
Invoke-Checked -FilePath 'dotnet' -ArgumentList $noBuildArguments -WorkingDirectory $nativeRoot
$noBuildResult = Invoke-PackageReplay -PublishDirectory $noBuildPublish `
    -ResultPath (Join-Path $scenarioRoot 'no-build-replay.json') -Scenario "$scenarioPrefix no-build publish"
$publishedResults += $noBuildResult

$trimmedPublish = Join-Path $scenarioRoot 'trimmed-publish'
$trimmedArguments = @(
    'publish', $nativeProject, '-c', 'Release', '-r', $rid, '-o', $trimmedPublish
) + $runtimeProperties + @(
    '-p:AibouPublishAot=false', '-p:PublishAot=false', '-p:RunAOTCompilation=false',
    '-p:PublishTrimmed=true', '-p:AibouSelfContained=true', '-p:SelfContained=true'
)
Invoke-Checked -FilePath 'dotnet' -ArgumentList $trimmedArguments -WorkingDirectory $nativeRoot
$trimmedResult = Invoke-PackageReplay -PublishDirectory $trimmedPublish `
    -ResultPath (Join-Path $scenarioRoot 'trimmed-replay.json') -Scenario "$scenarioPrefix trimmed publish"
$publishedResults += $trimmedResult

$aotPublish = Join-Path $scenarioRoot 'aot-publish'
$aotArguments = @(
    'publish', $nativeProject, '-c', 'Release', '-r', $rid, '-o', $aotPublish
) + $runtimeProperties + @(
    '-p:AibouPublishAot=true', '-p:PublishAot=true', '-p:RunAOTCompilation=true',
    '-p:PublishTrimmed=true', '-p:AibouSelfContained=true', '-p:SelfContained=true'
)
Invoke-Checked -FilePath 'dotnet' -ArgumentList $aotArguments -WorkingDirectory $nativeRoot
$aotResult = Invoke-PackageReplay -PublishDirectory $aotPublish `
    -ResultPath (Join-Path $scenarioRoot 'aot-replay.json') -Scenario "$scenarioPrefix AOT publish" -UseAppHost
$publishedResults += $aotResult

if ($PhysicalAcceptance) {
    $physicalSummary = [ordered]@{
        formatVersion = 1
        platform = $Platform
        backend = $Backend
        packageVersion = $version
        paths = @('normal-publish', 'no-build-publish', 'trimmed-publish', 'aot-publish')
        rayParity = [ordered]@{
            cpuStatus = [string]$publishedResults[0].physicalRayCpuStatus
            hardwareStatus = [string]$publishedResults[0].physicalRayHardwareStatus
            hardwareUnavailableReason = [string]$publishedResults[0].physicalRayHardwareUnavailableReason
        }
        pathTracing = [ordered]@{
            cpuStatus = [string]$publishedResults[0].physicalPathTracingCpuStatus
            gpuStatus = [string]$publishedResults[0].physicalPathTracingGpuStatus
            gpuUnavailableReason = [string]$publishedResults[0].physicalPathTracingGpuUnavailableReason
        }
        atmosphere = [ordered]@{
            status = [string]$publishedResults[0].physicalAtmosphereStatus
            metadataEnabled = [bool]$publishedResults[0].physicalAtmosphereMetadataEnabled
            enabled = [bool]$publishedResults[0].physicalAtmosphereEnabled
            passPresent = [bool]$publishedResults[0].physicalAtmospherePass
            daySkyLuma = [double]$publishedResults[0].physicalAtmosphereDaySkyLuma
            nightSkyLuma = [double]$publishedResults[0].physicalAtmosphereNightSkyLuma
            dayNightRatio = [double]$publishedResults[0].physicalAtmosphereDayNightRatio
            capture = [string]$publishedResults[0].physicalAtmosphereCapture
        }
        replays = @($publishedResults)
    }
    Set-Content -Path (Join-Path $scenarioRoot 'physical-acceptance-summary.json') `
        -Value ($physicalSummary | ConvertTo-Json -Depth 12) -Encoding utf8
    $verifiedPhysicalSummary = Get-Content -Raw (Join-Path $scenarioRoot 'physical-acceptance-summary.json') |
        ConvertFrom-Json
    $expectedPhysicalPaths = @('normal-publish', 'no-build-publish', 'trimmed-publish', 'aot-publish')
    if ($verifiedPhysicalSummary.formatVersion -ne 1 -or
        $verifiedPhysicalSummary.platform -ne $Platform -or
        $verifiedPhysicalSummary.backend -ne $Backend -or
        (@($verifiedPhysicalSummary.paths) -join '|') -ne ($expectedPhysicalPaths -join '|') -or
        @($verifiedPhysicalSummary.replays).Count -ne 4 -or
        $verifiedPhysicalSummary.rayParity.cpuStatus -ne 'passed' -or
        $verifiedPhysicalSummary.rayParity.hardwareStatus -notin @('passed', 'unavailable') -or
        ($verifiedPhysicalSummary.rayParity.hardwareStatus -eq 'unavailable' -and
            [string]::IsNullOrWhiteSpace([string]$verifiedPhysicalSummary.rayParity.hardwareUnavailableReason)) -or
        $verifiedPhysicalSummary.pathTracing.cpuStatus -ne 'passed' -or
        $verifiedPhysicalSummary.pathTracing.gpuStatus -notin @('passed', 'unavailable') -or
        ($verifiedPhysicalSummary.pathTracing.gpuStatus -eq 'unavailable' -and
            [string]::IsNullOrWhiteSpace([string]$verifiedPhysicalSummary.pathTracing.gpuUnavailableReason)) -or
        $verifiedPhysicalSummary.atmosphere.status -ne 'passed' -or
        !$verifiedPhysicalSummary.atmosphere.metadataEnabled -or
        !$verifiedPhysicalSummary.atmosphere.enabled -or
        !$verifiedPhysicalSummary.atmosphere.passPresent -or
        $verifiedPhysicalSummary.atmosphere.capture -ne 'pre-exposure HDR HALF sky pixels' -or
        $verifiedPhysicalSummary.atmosphere.daySkyLuma -le
            ($verifiedPhysicalSummary.atmosphere.nightSkyLuma + 0.001) -or
        $verifiedPhysicalSummary.atmosphere.dayNightRatio -le 1.1) {
        throw "Physical acceptance summary JSON did not preserve all four replay paths: $($verifiedPhysicalSummary | ConvertTo-Json -Compress)"
    }
    $expectedRayParityStatus = [string]$verifiedPhysicalSummary.rayParity.hardwareStatus
    if (@($verifiedPhysicalSummary.replays | Where-Object {
        $_.physicalRayCpuStatus -ne 'passed' -or $_.physicalRayHardwareStatus -ne $expectedRayParityStatus
    }).Count -gt 0) {
        throw "Physical acceptance replay paths reported inconsistent R3 ray parity evidence."
    }
    $expectedPathTracingGpuStatus = [string]$verifiedPhysicalSummary.pathTracing.gpuStatus
    if (@($verifiedPhysicalSummary.replays | Where-Object {
        $_.physicalPathTracingCpuStatus -ne 'passed' -or
        $_.physicalPathTracingGpuStatus -ne $expectedPathTracingGpuStatus
    }).Count -gt 0) {
        throw "Physical acceptance replay paths reported inconsistent R4 path-tracing evidence."
    }
    foreach ($replay in $verifiedPhysicalSummary.replays) {
        if ($replay.physicalAtmosphereStatus -ne 'passed' -or
            !$replay.physicalAtmosphereMetadataEnabled -or
            !$replay.physicalAtmosphereEnabled -or
            !$replay.physicalAtmospherePass -or
            $replay.physicalAtmosphereDaySkyLuma -le ($replay.physicalAtmosphereNightSkyLuma + 0.001) -or
            $replay.physicalAtmosphereDayNightRatio -le 1.1) {
            throw 'Physical acceptance summary omitted R6 day/night atmosphere evidence.'
        }
        foreach ($property in @(
            'physicalPathTracingCpuLinearRgbEnergyRed',
            'physicalPathTracingCpuLinearRgbEnergyGreen',
            'physicalPathTracingCpuLinearRgbEnergyBlue'
        )) {
            $value = $replay.$property
            if (($value -isnot [double] -and $value -isnot [long] -and $value -isnot [int]) -or
                ![double]::IsFinite([double]$value) -or [double]$value -le 0) {
                throw "Physical acceptance summary omitted positive finite CPU linear RGB energy '$property'."
            }
        }
        if (!$replay.physicalPathTracingCpuCheckpointResumed) {
            throw 'Physical acceptance summary omitted CPU path-tracing checkpoint-resume evidence.'
        }
        if ($expectedPathTracingGpuStatus -eq 'passed') {
            foreach ($property in @(
                'physicalPathTracingGpuLinearRgbEnergyRed',
                'physicalPathTracingGpuLinearRgbEnergyGreen',
                'physicalPathTracingGpuLinearRgbEnergyBlue'
            )) {
                $value = $replay.$property
                if (($value -isnot [double] -and $value -isnot [long] -and $value -isnot [int]) -or
                    ![double]::IsFinite([double]$value) -or [double]$value -le 0) {
                    throw "Physical acceptance summary omitted positive finite GPU linear RGB energy '$property'."
                }
            }
            if (!$replay.physicalPathTracingGpuCheckpointResumed) {
                throw 'Physical acceptance summary omitted GPU path-tracing checkpoint-resume evidence.'
            }
        }
    }
    Write-Host "Windows R1-R8 physical renderer acceptance passed: four compiler-free HDR replays, studio lights, ray refits, path tracing, checkpoint resume, dynamic glass, atmosphere, temporal upscaling, denoising, principled lighting and verified JSON outputs."
    return
}

if ($SurfaceReplay) {
    Invoke-Checked -FilePath 'dotnet' -ArgumentList $publishArguments -WorkingDirectory $nativeRoot
    $baselineResult = Invoke-PackageReplay -PublishDirectory $normalPublish `
        -ResultPath (Join-Path $scenarioRoot 'incremental-baseline-replay.json') `
        -Scenario "$scenarioPrefix unchanged normal publish after AOT"
    $initialPixel = [string] $normalResult.m3AuthoredDefault
    $baselinePixel = [string] $baselineResult.m3AuthoredDefault
    if ($baselinePixel -cne $initialPixel) {
        throw "The unchanged normal republish after AOT changed the M3 default pixel: $initialPixel -> $baselinePixel."
    }

    $helperPath = Join-Path (Join-Path $fixturePath 'M3ShaderLibrary') 'M3PigmentModule.cs'
    $helperSource = Get-Content -Raw $helperPath
    $oldHelperExpression = '0.02f * restNormal.z'
    if (!$helperSource.Contains($oldHelperExpression)) {
        throw "The M3 helper source did not contain the expected incremental edit point: $helperPath"
    }
    $incrementalSource = $helperSource.Replace($oldHelperExpression, '0.20f * restNormal.z')
    Set-Content -Path $helperPath -Value $incrementalSource -Encoding utf8
    Invoke-Checked -FilePath 'dotnet' -ArgumentList $publishArguments -WorkingDirectory $nativeRoot
    $incrementalResult = Invoke-PackageReplay -PublishDirectory $normalPublish `
        -ResultPath (Join-Path $scenarioRoot 'incremental-replay.json') `
        -Scenario "$scenarioPrefix helper-only incremental publish"
    $beforePixel = [Convert]::FromHexString($baselinePixel)
    $afterPixel = [Convert]::FromHexString([string] $incrementalResult.m3AuthoredDefault)
    $changedPixel = 0
    for ($channel = 0; $channel -lt 3; $channel++) {
        $changedPixel += [Math]::Abs([int] $beforePixel[$channel] - [int] $afterPixel[$channel])
    }
    if ($changedPixel -lt 5) {
        throw "The helper-only incremental publish did not change its M3 readback pixel: $baselinePixel -> $($incrementalResult.m3AuthoredDefault)."
    }
    $surfaceSummary = [ordered]@{
        formatVersion = 1
        platform = $Platform
        backend = $Backend
        packageVersion = $version
        paths = @('normal-publish', 'no-build-publish', 'trimmed-publish', 'aot-publish', 'normal-baseline-republish', 'helper-only-incremental-publish')
        replays = @($publishedResults) + @($baselineResult) + @($incrementalResult)
        incrementalHelperPixel = [ordered]@{
            before = $baselinePixel
            after = $incrementalResult.m3AuthoredDefault
            changedRgbLevels = $changedPixel
        }
    }
    Set-Content -Path (Join-Path $scenarioRoot 'surface-summary.json') `
        -Value ($surfaceSummary | ConvertTo-Json -Depth 12) -Encoding utf8
    Write-Host "Full standard surface replay passed: normal/no-build/trimmed/AOT, stable normal baseline after AOT, and helper-only pixel changed by $changedPixel RGB levels."
    return
}

$negativeRoot = Join-Path $fixturePath 'negative'
New-Item -ItemType Directory -Force -Path $negativeRoot | Out-Null
$negativeProject = Join-Path $negativeRoot 'RuntimeGraphNegative.csproj'
Copy-Item -Path (Join-Path $fixtureSource 'RuntimeGraphNegative.csproj') -Destination $negativeProject -Force
Copy-Item -Path (Join-Path $fixtureSource 'RuntimeGraphNegative.cs') -Destination (Join-Path $negativeRoot 'Program.cs') -Force
$negativeText = Get-Content -Raw $negativeProject
Set-Content -Path $negativeProject -Value $negativeText.Replace('__AIBOU_VERSION__', $version) -Encoding utf8
$negativeArguments = @(
    'publish', $negativeProject, '-c', 'Release', '-r', $rid
) + $runtimeProperties
$negativePublish = Invoke-Capture -FilePath 'dotnet' -ArgumentList $negativeArguments -WorkingDirectory $nativeRoot
if ($negativePublish.ExitCode -eq 0 -or $negativePublish.Output -notmatch 'AIBOU099') {
    throw "Packaged runtime-only graph negative fixture did not fail with AIBOU099:`n$($negativePublish.Output)"
}
Set-Content -Path (Join-Path $scenarioRoot 'negative-runtime-graph.txt') -Value $negativePublish.Output -Encoding utf8

$analyzerNegativeRoot = Join-Path $fixturePath 'analyzer-negative'
New-Item -ItemType Directory -Force -Path $analyzerNegativeRoot | Out-Null
$analyzerNegativeProject = Join-Path $analyzerNegativeRoot 'AnalyzerBoundaryNegative.csproj'
Copy-Item -Path (Join-Path $fixtureSource 'AnalyzerBoundaryNegative.csproj') -Destination $analyzerNegativeProject -Force
Copy-Item -Path (Join-Path $fixtureSource 'AnalyzerBoundaryNegative.cs') -Destination (Join-Path $analyzerNegativeRoot 'Program.cs') -Force
$analyzerNegativeText = Get-Content -Raw $analyzerNegativeProject
Set-Content -Path $analyzerNegativeProject -Value $analyzerNegativeText.Replace('__AIBOU_VERSION__', $version) -Encoding utf8
$analyzerNegativeArguments = @(
    'publish', $analyzerNegativeProject, '-c', 'Release', '-r', $rid
) + $runtimeProperties
$analyzerNegative = Invoke-Capture -FilePath 'dotnet' -ArgumentList $analyzerNegativeArguments -WorkingDirectory $nativeRoot
foreach ($diagnostic in @('AIBOU083', 'AIBOU084', 'AIBOU085', 'AIBOU086')) {
    if ($analyzerNegative.Output -notmatch $diagnostic) {
        throw "The installed SDK consumer did not report ${diagnostic}:`n$($analyzerNegative.Output)"
    }
}
if ($analyzerNegative.ExitCode -eq 0) {
    throw 'The installed SDK consumer accepted shader boundary violations.'
}
Set-Content -Path (Join-Path $scenarioRoot 'negative-sdk-analyzers.txt') -Value $analyzerNegative.Output -Encoding utf8

$wrongBackendArguments = @(
    'msbuild', $nativeProject, '-t:AibouCookContent', '-p:Configuration=Release',
    "-p:AibouCookTarget=$replayPlatform", '-p:AibouGraphicsBackends=WebGPU'
) + @("-p:RuntimeIdentifier=$rid", "-p:ReplayPlatform=$replayPlatform", "-p:ReplayBackend=$Backend", '-nologo')
$wrongBackend = Invoke-Capture -FilePath 'dotnet' -ArgumentList $wrongBackendArguments -WorkingDirectory $nativeRoot
if ($wrongBackend.ExitCode -eq 0 -or $wrongBackend.Output -notmatch 'Graphics backend\(s\).*WebGPU.*not supported') {
    throw "Unsupported backend negative fixture did not reject WebGPU for ${Platform}:`n$($wrongBackend.Output)"
}
Set-Content -Path (Join-Path $scenarioRoot 'negative-unsupported-backend.txt') -Value $wrongBackend.Output -Encoding utf8

$metrics = [ordered]@{
    formatVersion = 1
    scenarios = @(
        [ordered]@{
            id = $scenarioPrefix
            runner = "$Platform-$($Backend.ToLowerInvariant())"
            status = 'passed'
            metrics = [ordered]@{
                archiveBytes = $normalResult.archiveBytes
                variantCount = $normalResult.variantCount
                allocationsBytes = $normalResult.allocationsBytes
                pipelineCount = $normalResult.pipelineCount
                cookMilliseconds = [Math]::Round($directCookTimer.Elapsed.TotalMilliseconds, 3)
            }
        }
    )
}
$metricsPath = Join-Path $scenarioRoot 'sdk-metrics.json'
Set-Content -Path $metricsPath -Value ($metrics | ConvertTo-Json -Depth 8) -Encoding utf8
$runSummary = [ordered]@{
    formatVersion = 1
    platform = $Platform
    backend = $Backend
    packageVersion = $version
    sdkRoot = $sdkRoot
    directCookMilliseconds = [Math]::Round($directCookTimer.Elapsed.TotalMilliseconds, 3)
    paths = @('direct-cook', 'normal-publish', 'no-build-publish', 'trimmed-publish', 'aot-publish')
    replays = $publishedResults
    negativeCases = @(
        'runtime-only graph rejected with AIBOU099',
        'installed SDK analyzer package reports AIBOU083-AIBOU086',
        'unsupported graphics backend rejected'
    )
}
Set-Content -Path (Join-Path $scenarioRoot 'summary.json') -Value ($runSummary | ConvertTo-Json -Depth 12) -Encoding utf8
Write-Host "Installed SDK $Platform/$Backend package harness passed: $scenarioRoot"

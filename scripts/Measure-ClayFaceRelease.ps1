[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PackageRoot,
    [Parameter(Mandatory)] [string] $FixtureRoot,
    [Parameter(Mandatory)] [string] $Feed,
    [ValidateSet('win-arm64', 'win-x64')] [string] $RuntimeIdentifier = 'win-x64',
    [string] $BaselineDirectory,
    [string] $DependencySource = 'https://api.nuget.org/v3/index.json'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path "$PSScriptRoot\..").Path
$sdk = (Resolve-Path $PackageRoot).Path
$feedPath = (Resolve-Path $Feed).Path
$root = [IO.Path]::GetFullPath($FixtureRoot)
if ($root -eq $repo -or $root.StartsWith("$repo\", [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Release fixtures must be outside the checkout.'
}
$nuspec = [xml](Get-Content (Join-Path $sdk 'aibou.sdk.nuspec') -Raw)
$version = $nuspec.package.metadata.version
if ($nuspec.package.metadata.id -ne 'Aibou.Sdk' -or !$version) { throw 'Expected an extracted Aibou.Sdk.' }
$work = Join-Path $root 'artifacts\clayface'
$game = Join-Path $work 'game'
$published = Join-Path $work 'published'
$shots = Join-Path $work 'shots'
if (Test-Path $work) { throw "Use a fresh fixture directory for a cold cook: $work" }
New-Item -ItemType Directory -Path $game,$shots | Out-Null
$demo = Join-Path $repo 'demos\Aibou.ClayFace'
Copy-Item "$demo\*.cs","$repo\tests\_release-evidence\ClayFaceProbe.cs","$repo\tests\_release-evidence\ClayFaceTiming.targets" $game
New-Item -ItemType Directory -Path (Join-Path $game 'Materials') | Out-Null
Copy-Item "$repo\samples\Materials\Clay\ClaySurface.cs","$repo\samples\Materials\Clay\ClayPrints.cs" (Join-Path $game 'Materials')
[xml]$project = Get-Content "$demo\Aibou.ClayFace.csproj" -Raw
$project.Project.SetAttribute('Sdk', "Aibou.Sdk/$version")
foreach ($import in @($project.Project.Import)) { [void]$project.Project.RemoveChild($import) }
foreach ($reference in @($project.Project.ItemGroup.ProjectReference)) {
    $package = $project.CreateElement('PackageReference')
    $package.SetAttribute('Include', [IO.Path]::GetFileNameWithoutExtension($reference.Include))
    $package.SetAttribute('Version', $version)
    [void]$reference.ParentNode.ReplaceChild($package, $reference)
}
$timing = $project.CreateElement('Import')
$timing.SetAttribute('Project', 'ClayFaceTiming.targets')
[void]$project.Project.AppendChild($timing)
$project.Save("$game\Aibou.ClayFace.csproj")
@"
<configuration>
  <packageSources>
    <clear />
    <add key="sdk" value="$([Security.SecurityElement]::Escape($feedPath))" />
    <add key="dependencies" value="$([Security.SecurityElement]::Escape($DependencySource))" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="sdk"><package pattern="Aibou.*" /></packageSource>
    <packageSource key="dependencies"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content "$game\NuGet.Config"

$saved = @{}
foreach ($key in 'TEMP','TMP','PATH','NUGET_PACKAGES','VULKAN_SDK','AIBOU_DXC_PATH') {
    $saved[$key] = [Environment]::GetEnvironmentVariable($key)
}
Push-Location $game
try {
    $env:NUGET_PACKAGES = Split-Path (Split-Path $sdk)
    $build = @('-c','Release','-r',$RuntimeIdentifier,'-p:AibouPublishAot=false','-p:AibouSelfContained=false','-p:PublishTrimmed=false')
    if (!$BaselineDirectory) {
        $BaselineDirectory = (New-Item -ItemType Directory "$work\development").FullName
        $env:TEMP = $env:TMP = $BaselineDirectory
        dotnet build @build -o "$work\dev-player"
        if ($LASTEXITCODE) { throw 'Development player build failed.' }
        foreach ($backend in 'D3D12','Vulkan') {
            $options = @('--capture')
            if ($backend -eq 'Vulkan') { $options += '--vulkan' }
            & "$work\dev-player\Aibou.ClayFace.exe" @options
            if ($LASTEXITCODE) { throw "$backend development capture failed." }
        }
    }
    $env:TEMP = $env:TMP = $shots
    dotnet publish @build -o $published
    if ($LASTEXITCODE) { throw 'ClayFace publish failed.' }
    $ticks = Get-Content "$game\cook.ticks"
    $duration = ([long]$ticks[1] - [long]$ticks[0]) / [TimeSpan]::TicksPerMillisecond
    if ($duration -le 0) { throw 'No measured cook duration.' }
    if (Get-ChildItem $published -Recurse -File -Include dxc.exe,dxcompiler.dll,naga.exe) {
        throw 'Compiler found in player payload.'
    }
    $env:PATH = "$env:SystemRoot\System32;$env:ProgramFiles\dotnet"
    $env:AIBOU_DXC_PATH = $env:VULKAN_SDK = $null
    $samples = @()
    $variants = 0
    $pipelines = 0
    $archiveBytes = 0
    Set-Location $published
    foreach ($backend in 'Direct3D 12','Vulkan') {
        $options = @('--capture')
        if ($backend -eq 'Vulkan') { $options += '--vulkan' }
        $output = & .\Aibou.ClayFace.exe @options
        $output | Write-Host
        if ($LASTEXITCODE) { throw "$backend packaged capture failed." }
        $summary = @($output -match '^ClayFace metrics:')
        if ($summary.Count -ne 1 -or $summary[0] -notmatch '^ClayFace metrics: ([1-9]\d*) variants, ([1-9]\d*) bytes, ([1-9]\d*) pipelines$') {
            throw "Missing $backend archive replay metrics."
        }
        $variants += [int]$Matches[1]
        $archiveBytes = [int]$Matches[2]
        $pipelines = [Math]::Max($pipelines, [int]$Matches[3])
        foreach ($pose in 'rest','pins','clay','jelly') {
            $name = "ClayFace-$backend-$pose.png"
            $hash = (Get-FileHash "$shots\$name").Hash
            if ($hash -ne (Get-FileHash "$BaselineDirectory\$name").Hash) { throw "Image mismatch: $name" }
            $line = @($output -match ([regex]::Escape($name) + ' '))
            if ($line.Count -ne 1 -or $line[0] -notmatch 'toy \+ HUD (\d+) B/frame, host tick (\d+) B/frame') {
                throw "Missing allocation measurements for $name."
            }
            $samples += @{ backend=$backend; pose=$pose; sha256=$hash; toy=[long]$Matches[1]; hostBytes=[long]$Matches[2] }
        }
    }
    $scenarios = foreach ($group in 'rest','stretch-pin','look-modes') {
        $poses = switch ($group) { 'rest' { 'rest' } 'stretch-pin' { 'pins' } 'look-modes' { 'clay'; 'jelly' } }
        $observations = @($samples | Where-Object { $_.pose -in $poses })
        $metrics = @{ allocationsBytes=($observations.toy | Measure-Object -Maximum).Maximum; pipelineCount=$pipelines }
        if ($group -eq 'rest') {
            $metrics.variantCount = $variants
            $metrics.archiveBytes = $archiveBytes
            $metrics.cookMilliseconds = $duration
        }
        @{ id="clayface-$group"; runner='windows-native'; status='passed'; pngParity=$true; metrics=$metrics; observations=$observations }
    }
    @{ formatVersion=1; scenarios=$scenarios } | ConvertTo-Json -Depth 8 | Set-Content "$root\clayface-metrics.json"
} finally {
    Pop-Location
    foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
}

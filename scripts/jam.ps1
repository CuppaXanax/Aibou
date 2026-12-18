#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position=0)]
    [ValidateSet('new','build','run','cook','publish','deploy')]
    [string]$Action,
    [Parameter(Mandatory, Position=1)]
    [ValidatePattern('^[A-Za-z][A-Za-z0-9_]{0,63}$')]
    [string]$Name,
    [Parameter(Position=2)]
    [ValidateSet('win-x64','win-arm64','web')]
    [string]$Target = 'win-x64',
    [ValidatePattern('^[a-z0-9][a-z0-9-]*/[a-z0-9][a-z0-9-]*$')]
    [string]$Itch,
    [uint32]$SteamAppId,
    [uint32]$SteamDepotId,
    [ValidatePattern('^[A-Za-z0-9_]+$')]
    [string]$SteamUser,
    [switch]$Smoke
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$game = Join-Path $root "demos\$Name"
$output = Join-Path $root "artifacts\$Name"
$cook = Join-Path $output 'cook'
$web = $Target -eq 'web'
$cookTarget = if ($web) { 'web' } else { 'windows' }
$windows = Join-Path $game "Windows\$Name.csproj"
if (!(Test-Path $windows)) { $windows = Join-Path $game "$Name.csproj" }

function Invoke-Tool([string]$File, [string[]]$Arguments) {
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File failed (exit $LASTEXITCODE)." }
}

if ($Action -eq 'new') {
    if (Test-Path $game) { throw "$game already exists." }
    $hive = Join-Path $root 'artifacts\template-hive'
    Invoke-Tool dotnet @('new','install',"$root\templates",'--force','--debug:custom-hive',$hive)
    Invoke-Tool dotnet @('new','aibou-jam','-n',$Name,'-o',$game,'--debug:custom-hive',$hive)
    Write-Host "Edit demos\$Name\Game.cs, then run .\scripts\jam.ps1 run $Name"
    return
}

if (!(Test-Path $game -PathType Container)) { throw "No demos\$Name. Run jam.ps1 new $Name first." }
if ($Action -eq 'deploy') {
    if ($Itch -and !$SteamAppId -and !$SteamDepotId -and !$SteamUser) {
        $uploader = (Get-Command butler -CommandType Application).Source
    } elseif (!$web -and !$Itch -and $SteamAppId -and $SteamDepotId -and $SteamUser) {
        $uploader = (Get-Command steamcmd -CommandType Application).Source
    } else {
        throw 'Specify -Itch owner/slug OR (Windows only) -SteamAppId, -SteamDepotId and -SteamUser.'
    }
} elseif ($Itch -or $SteamAppId -or $SteamDepotId -or $SteamUser) {
    throw 'Store parameters require deploy. Publish is local only.'
}

$content = Join-Path $game 'Content'
$hasContent = Test-Path $content -PathType Container
if ($hasContent -or $Action -eq 'cook') {
    $cookArgs = @('run','--project',"$root\tools\Aibou.Cooker",'-c','Release','--','cook','--source',$content,'--output',$cook,'--target',$cookTarget,'--configuration',$(if ($Action -in 'publish','deploy') { 'Release' } else { 'Debug' }))
    Invoke-Tool dotnet $cookArgs
}
if ($Action -eq 'cook') { return }

function Copy-Content([string]$Destination) {
    if ($hasContent) {
        $dir = New-Item -ItemType Directory -Path "$Destination\Content" -Force
        Copy-Item -Path "$cook\package\*" -Destination $dir.FullName -Recurse -Force
    }
}

if ($Action -in 'build','run') {
    if ($web) { throw 'Use publish with target web and serve the resulting index.html over localhost.' }
    Invoke-Tool dotnet @('build',$windows,'-c','Debug','-v','quiet')
    $bin = Join-Path (Split-Path $windows) 'bin\Debug\net11.0'
    Copy-Content $bin
    if ($Action -eq 'build') { return }
    if (!$Smoke) {
        Invoke-Tool dotnet @('watch','--project',$windows,'run')
        return
    }
    Invoke-Tool "$bin\$Name.exe" @('--smoke','--software')
    return
}

# A fresh staging directory prevents deleted assets and old shader captures leaking into a release.
$release = Join-Path $output "$Target\$([guid]::NewGuid().ToString('N'))"
$stage = Join-Path $release 'build'
$project = if ($web) { "$game\Web\Web.csproj" } else { $windows }
if (!(Test-Path $project)) { throw "Missing $Target host: $project" }
$publish = @('publish',$project,'-c','Release','-o',$stage,'-v','quiet',"-p:AibouPackagedProject=$([IO.Path]::GetFileNameWithoutExtension($project))")
if ($web) {
    & "$PSScriptRoot\bvt.ps1" -BridgesOnly
    Invoke-Tool dotnet ($publish + @('-p:CopyOutputSymbolsToPublishDirectory=false'))
    $payload = Join-Path $stage 'wwwroot'
    foreach ($file in 'index.html','main.js','_framework\dotnet.js','aibou-webgpu.js','aibou-audio.js') {
        if (!(Test-Path "$payload\$file" -PathType Leaf)) { throw "Web export missing $file" }
    }
    Copy-Content $payload
    Invoke-Tool node @("$PSScriptRoot\jam-browser.mjs",$payload,'--capture')
    Invoke-Tool node @("$PSScriptRoot\jam-browser.mjs",$payload)
    $channel = 'html5'
} else {
    Invoke-Tool dotnet ($publish + @('-r',$Target,'--self-contained','true'))
    $payload = $stage
    $symbols = New-Item -ItemType Directory -Path "$release\symbols"
    Get-ChildItem -LiteralPath $stage -File -Filter '*.pdb' | Move-Item -Destination $symbols.FullName
    Copy-Content $payload
    $exe = "$stage\$Name.exe"
    Invoke-Tool $exe @('--smoke','--software','--capture-shaders')
    if (!(Test-Path "$stage\shaders.bin" -PathType Leaf)) { throw 'The smoke host did not capture shaders.bin.' }
    Invoke-Tool $exe @('--smoke','--software')
    $channel = $Target.Replace('win-', 'windows-')
}

$zip = Join-Path $output "$Name-$Target.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($payload, "$release\game.zip")
[IO.File]::Move("$release\game.zip", $zip, $true)
Write-Host "Ready: $zip`nUnpacked: $payload"
if ($Action -ne 'deploy') { return }

if ($Itch) {
    Invoke-Tool $uploader @('push',$payload,"${Itch}:$channel")
} else {
    # SteamPipe stages a build only; publishing a live branch remains a Steamworks decision.
    $vdf = "$release\app_build.vdf"
    @"
"AppBuild"
{
    "AppID" "$SteamAppId"
    "Desc" "$Name $Target"
    "BuildOutput" "steam-output"
    "ContentRoot" "build"
    "Depots"
    {
        "$SteamDepotId"
        {
            "FileMapping"
            {
                "LocalPath" "*"
                "DepotPath" "."
                "Recursive" "1"
            }
        }
    }
}
"@ | Set-Content -LiteralPath $vdf -Encoding utf8NoBOM
    Invoke-Tool $uploader @('+login',$SteamUser,'+run_app_build',$vdf,'+quit')
}

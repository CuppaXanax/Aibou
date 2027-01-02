# Builds SixPence.vst3 for x64 and ARM64 hosts. -Install also copies it to this user's VST3 folder.
param([string]$Output = "$PSScriptRoot\artifacts", [switch]$Install)
$ErrorActionPreference = 'Stop'

$bundle = Join-Path $Output 'SixPence.vst3'
if (Test-Path $bundle) { Remove-Item $bundle -Recurse -Force }
foreach ($target in @(@('win-x64', 'x86_64-win'), @('win-arm64', 'arm64-win'))) {
    $publish = Join-Path $Output "publish\$($target[0])"
    dotnet publish "$PSScriptRoot\src\Aibou.SixPence.Vst" -c Release -r $target[0] -o $publish -v q
    if ($LASTEXITCODE) { throw "Publishing $($target[0]) failed" }
    $folder = New-Item -ItemType Directory -Force (Join-Path $bundle "Contents\$($target[1])")
    Copy-Item "$publish\SixPence.Vst.dll" "$folder\SixPence.vst3"
}
if ($Install) {
    $plugins = New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\Programs\Common\VST3"
    $installed = Join-Path $plugins 'SixPence.vst3'
    if (Test-Path $installed) { Remove-Item $installed -Recurse -Force }
    Copy-Item $bundle $installed -Recurse
    Write-Host "Installed $installed"
}
Write-Host "Built $bundle"

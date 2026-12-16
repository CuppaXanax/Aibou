#requires -Version 7.2
[CmdletBinding()]
param([switch]$RequireReleasedBaseline)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$checked = 0
foreach ($project in Get-ChildItem "$root\src" -Recurse -Filter '*.csproj' -File) {
    $ledger = Join-Path $project.DirectoryName 'PublicAPI.Shipped.txt'
    if (!(Test-Path -LiteralPath $ledger)) { throw "Missing API ledger: $ledger" }
    if (!(Select-String -LiteralPath $ledger -Pattern '^\s*[^#\s]' -Quiet)) { continue }

    $baseline = dotnet msbuild $project.FullName -nologo -p:Configuration=Release -getProperty:PackageValidationBaselineVersion
    if ($LASTEXITCODE -or $baseline -notmatch '^\d+\.\d+\.\d+$') {
        throw "$($project.BaseName) has shipped APIs but no stable PackageValidationBaselineVersion."
    }
    Write-Host "Comparing $($project.BaseName) with $baseline"
    dotnet pack $project.FullName -c Release -p:EnablePackageValidation=true -o "$root\artifacts\package-validation"
    if ($LASTEXITCODE) { throw "Package compatibility failed for $($project.BaseName)" }
    $checked++
}
if (!$checked -and $RequireReleasedBaseline) {
    throw 'No shipped API contracts. Release compatibility requires a published stable package baseline.'
}
if (!$checked) { Write-Host 'No shipped API contracts yet; no release comparison performed.' }
else { Write-Host "Validated $checked released packages." }

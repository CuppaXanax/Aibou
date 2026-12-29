[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PackageRoot,

    [Parameter(Mandatory)]
    [string] $FixtureRoot,

    [string] $BudgetPath = (Join-Path $PSScriptRoot '..\tests\_release-evidence\budgets.json')
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseMetrics.psm1') -Force

function Read-JsonObject([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Required evidence file is missing: $Path"
    }
    $value = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
    if ($value -isnot [System.Collections.IDictionary]) {
        throw "Expected a JSON object in '$Path'."
    }
    return $value
}

try {
    if (-not (Test-Path -LiteralPath $PackageRoot -PathType Container)) {
        throw "Installed package root is missing: $PackageRoot"
    }
    if (-not (Get-ChildItem -LiteralPath $PackageRoot -Filter '*.nuspec' -File -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1)) {
        throw "Installed package root has no extracted NuGet .nuspec marker: $PackageRoot"
    }
    if (-not (Test-Path -LiteralPath $FixtureRoot -PathType Container)) {
        throw "External fixture root is missing: $FixtureRoot"
    }

    $probes = Read-JsonObject (Join-Path $FixtureRoot 'probes.json')
    $report = Read-JsonObject (Join-Path $FixtureRoot 'release-metrics.json')
    $budgets = Read-JsonObject $BudgetPath
    $gate = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets

    foreach ($issue in $gate.Issues) {
        Write-Error $issue -ErrorAction Continue
    }
    if (-not $gate.Passed) {
        Write-Error 'Release metrics gate is blocked or over budget.' -ErrorAction Continue
        exit 1
    }

    Write-Output 'Release metrics gate passed for all required scenarios and reviewed budgets.'
    exit 0
} catch {
    Write-Error $_
    exit 1
}

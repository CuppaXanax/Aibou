[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $FixtureRoot
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath($FixtureRoot)
$manifestPath = Join-Path $root 'probes.json'
$clayFacePath = Join-Path $root 'clayface-metrics.json'
$outputPath = Join-Path $root 'release-metrics.json'
$requiredIds = @(
    'clayface-rest',
    'clayface-stretch-pin',
    'clayface-look-modes',
    'animated-material',
    'mixed-capability-compute',
    'browser-fixtures',
    'engine-npr-golden'
)
$clayFaceIds = @('clayface-rest', 'clayface-stretch-pin', 'clayface-look-modes')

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

function Add-Scenario([string] $Id, [System.Collections.IDictionary] $Source, [bool] $ClayFace) {
    if (-not $ClayFace -and $Source.formatVersion -ne 1) {
        $issues.Add("Evidence '$Id' has unsupported formatVersion '$($Source.formatVersion)'.")
        return
    }
    if ([string]$Source.id -cne $Id) {
        $issues.Add("Evidence '$Id' contains mismatched id '$($Source.id)'.")
        return
    }

    $expectedRunner = [string]$probeById[$Id].runner
    if ([string]::IsNullOrWhiteSpace($expectedRunner) -or [string]$Source.runner -cne $expectedRunner) {
        $issues.Add("Evidence '$Id' ran on '$($Source.runner)', expected '$expectedRunner'.")
        return
    }
    if ($ClayFace) {
        if ($Source.pngParity -isnot [bool] -or !$Source.pngParity) {
            $issues.Add("ClayFace evidence '$Id' must prove exact PNG parity with pngParity=true.")
            return
        }
        if ($Source.status -cne 'passed') {
            $issues.Add("ClayFace evidence '$Id' status is '$($Source.status)', not 'passed'.")
            return
        }
    } elseif ($Source.status -cne 'passed') {
        $issues.Add("Evidence '$Id' status is '$($Source.status)', not 'passed'.")
        return
    }

    $reportScenarios.Add([ordered]@{
        id = $Id
        runner = $expectedRunner
        status = 'passed'
        metrics = $Source.metrics
        pngParity = if ($ClayFace) { $true } else { $null }
        details = $Source.details
    })
}

if (-not (Test-Path -LiteralPath $root -PathType Container)) {
    throw "External fixture root is missing: $root"
}
$manifest = Read-JsonObject $manifestPath
if ($manifest.formatVersion -ne 1) {
    throw "Unsupported probes formatVersion '$($manifest.formatVersion)'."
}
$probeById = @{}
foreach ($probe in @($manifest.scenarios)) {
    $id = [string]$probe.id
    if ([string]::IsNullOrWhiteSpace($id) -or $probeById.ContainsKey($id)) {
        throw "Probe manifest contains a missing or duplicate scenario id '$id'."
    }
    $probeById[$id] = $probe
}
$issues = [System.Collections.Generic.List[string]]::new()
$reportScenarios = [System.Collections.Generic.List[object]]::new()
foreach ($id in $requiredIds) {
    if (-not $probeById.ContainsKey($id) -or $probeById[$id].required -ne $true) {
        $issues.Add("Required scenario '$id' is missing or not marked required in probes.json.")
    }
}

$clayFace = $null
try {
    $clayFace = Read-JsonObject $clayFacePath
    if ($clayFace.formatVersion -ne 1) {
        $issues.Add("Unsupported ClayFace metrics formatVersion '$($clayFace.formatVersion)'.")
        $clayFace = $null
    }
} catch {
    $issues.Add($_.Exception.Message)
}
if ($null -ne $clayFace) {
    $clayFaceById = @{}
    foreach ($scenario in @($clayFace.scenarios)) {
        $id = [string]$scenario.id
        if ([string]::IsNullOrWhiteSpace($id) -or $clayFaceById.ContainsKey($id)) {
            $issues.Add("ClayFace metrics contain a missing or duplicate scenario id '$id'.")
            continue
        }
        $clayFaceById[$id] = $scenario
    }
    foreach ($id in $clayFaceIds) {
        if ($clayFaceById.ContainsKey($id)) {
            Add-Scenario $id $clayFaceById[$id] $true
        } else {
            $issues.Add("ClayFace scenario '$id' is absent.")
        }
    }
}

foreach ($id in @('animated-material', 'mixed-capability-compute', 'browser-fixtures', 'engine-npr-golden')) {
    $path = Join-Path $root "artifacts\$id\verify.json"
    try {
        $scenario = Read-JsonObject $path
        Add-Scenario $id $scenario $false
    } catch {
        $issues.Add($_.Exception.Message)
    }
}

$report = [ordered]@{
    formatVersion = 1
    scenarios = @($reportScenarios)
}
$report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $outputPath -Encoding utf8
foreach ($issue in $issues) {
    Write-Error $issue -ErrorAction Continue
}
if ($issues.Count -gt 0) {
    Write-Error "Wrote partial report to '$outputPath'; required evidence is incomplete." -ErrorAction Continue
    exit 1
}
Write-Output "Merged measured release evidence to '$outputPath'."

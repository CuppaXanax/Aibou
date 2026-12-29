[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $FixtureRoot,

    [string] $OutputPath = (Join-Path $PSScriptRoot '..\tests\_release-evidence\budgets.json')
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath($FixtureRoot)
$manifestPath = Join-Path $root 'probes.json'
$reportPath = Join-Path $root 'release-metrics.json'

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

function Test-JsonNumber($Value) {
    if ($null -eq $Value) {
        return $false
    }
    $typeCode = [System.Type]::GetTypeCode($Value.GetType())
    return $typeCode -in @(
        [System.TypeCode]::SByte,
        [System.TypeCode]::Byte,
        [System.TypeCode]::Int16,
        [System.TypeCode]::UInt16,
        [System.TypeCode]::Int32,
        [System.TypeCode]::UInt32,
        [System.TypeCode]::Int64,
        [System.TypeCode]::UInt64,
        [System.TypeCode]::Single,
        [System.TypeCode]::Double,
        [System.TypeCode]::Decimal
    )
}

$manifest = Read-JsonObject $manifestPath
$report = Read-JsonObject $reportPath
if ($manifest.formatVersion -ne 1 -or $report.formatVersion -ne 1) {
    throw 'Release budget proposals require formatVersion 1 probe and report files.'
}

$probesById = @{}
foreach ($probe in @($manifest.scenarios)) {
    $id = [string]$probe.id
    if ([string]::IsNullOrWhiteSpace($id) -or $probesById.ContainsKey($id)) {
        throw "Probe manifest contains a missing or duplicate scenario id '$id'."
    }
    $probesById[$id] = $probe
}
$observationsById = @{}
foreach ($scenario in @($report.scenarios)) {
    $id = [string]$scenario.id
    if ([string]::IsNullOrWhiteSpace($id) -or $observationsById.ContainsKey($id)) {
        throw "Release metrics contain a missing or duplicate scenario id '$id'."
    }
    $observationsById[$id] = $scenario
}

$budgetScenarios = [ordered]@{}
$missing = [System.Collections.Generic.List[string]]::new()
foreach ($probe in @($manifest.scenarios | Where-Object required -eq $true)) {
    $id = [string]$probe.id
    if (-not $observationsById.ContainsKey($id)) {
        $missing.Add($id)
        continue
    }

    $observed = $observationsById[$id]
    if ($observed.status -cne 'passed' -or $observed.runner -cne $probe.runner) {
        $missing.Add($id)
        continue
    }
    if ($observed.metrics -isnot [System.Collections.IDictionary]) {
        $missing.Add($id)
        continue
    }

    $scenarioBudgets = [ordered]@{}
    foreach ($metricName in @($probe.metrics)) {
        if (-not $observed.metrics.Contains([string]$metricName) -or
            -not (Test-JsonNumber $observed.metrics[[string]$metricName])) {
            $missing.Add("$id.$metricName")
            continue
        }

        $metric = [string]$metricName
        $baseline = [double]$observed.metrics[$metric]
        if ([double]::IsNaN($baseline) -or [double]::IsInfinity($baseline) -or $baseline -lt 0 -or
            ($metric -ceq 'pixelSsim' -and $baseline -gt 1) -or
            ($metric -in @('allocationsBytes', 'variantCount', 'archiveBytes', 'pipelineCount') -and
                $baseline -ne [math]::Truncate($baseline))) {
            $missing.Add("$id.$metric (invalid numeric domain)")
            continue
        }
        $direction = if ($metric -ceq 'pixelSsim') { 'higher' } else { 'lower' }
        if ($metric -ceq 'pixelRmse') {
            if ($baseline -gt 2.0) {
                throw "Observed pixel RMSE for '$id' exceeds ADR-0033's 2.0 tolerance; no budget can be proposed."
            }
            $maxRegression = 2.0 - $baseline
            $rationale = 'Proposed boundary reuses ADR-0033 RMSE <= 2.0; baseline is this measured worst NPR golden comparison.'
        } elseif ($metric -ceq 'pixelSsim') {
            if ($baseline -lt 0.98 -or $baseline -gt 1.0) {
                throw "Observed pixel SSIM for '$id' is outside ADR-0033's [0.98, 1.0] accepted range; no budget can be proposed."
            }
            $maxRegression = $baseline - 0.98
            $rationale = 'Proposed boundary reuses ADR-0033 SSIM >= 0.98; baseline is this measured worst NPR golden comparison.'
        } else {
            $maxRegression = 0.0
            $rationale = 'Proposed no-growth budget freezes the observed value until repeat-run spread and intentional changes receive human review.'
        }

        $scenarioBudgets[$metric] = [ordered]@{
            baseline = $baseline
            maxRegression = $maxRegression
            direction = $direction
            rationale = $rationale
        }
    }
    if ($scenarioBudgets.Count -gt 0) {
        $budgetScenarios[$id] = $scenarioBudgets
    }
}

if ($budgetScenarios.Count -eq 0) {
    throw 'No measured numeric metrics were available; existing budgets were left unchanged.'
}
$budgets = [ordered]@{
    formatVersion = 1
    reviewed = $false
    proposalStatus = 'proposed'
    rationale = 'Baselines come only from passing measured reports. These proposals are not human-reviewed and do not enable the CI gate.'
    scenarios = $budgetScenarios
}
$resolvedOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
$directory = Split-Path -Parent $resolvedOutputPath
if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
    throw "Budget output directory is missing: $directory"
}
$budgets | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $resolvedOutputPath -Encoding utf8
Write-Output "Wrote unreviewed proposals for $($budgetScenarios.Count) measured scenarios to '$resolvedOutputPath'."
if ($missing.Count -gt 0) {
    Write-Warning "No proposed budgets for missing, unpassed, or unmeasured scenarios: $($missing -join ', ')."
}

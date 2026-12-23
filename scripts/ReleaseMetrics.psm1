Set-StrictMode -Version Latest

function Get-ReleaseMetricsGateResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [System.Collections.IDictionary] $Probes,
        [Parameter(Mandatory)]
        [System.Collections.IDictionary] $Report,
        [Parameter(Mandatory)]
        [System.Collections.IDictionary] $Budgets
    )

    $issues = [System.Collections.Generic.List[string]]::new()
    if ($Probes.formatVersion -ne 1) {
        $issues.Add("Unsupported probes formatVersion '$($Probes.formatVersion)'.")
    }
    if ($Report.formatVersion -ne 1) {
        $issues.Add("Unsupported release-metrics formatVersion '$($Report.formatVersion)'.")
    }
    if ($Budgets.formatVersion -ne 1) {
        $issues.Add("Unsupported budgets formatVersion '$($Budgets.formatVersion)'.")
    }
    if ($Budgets.reviewed -isnot [bool] -or !$Budgets.reviewed) {
        $issues.Add("Release budgets are not marked reviewed.")
    }

    $requiredScenarioIds = @(
        "clayface-rest",
        "clayface-stretch-pin",
        "clayface-look-modes",
        "animated-material",
        "mixed-capability-compute",
        "browser-fixtures",
        "engine-npr-golden"
    )
    $requiredMetrics = @(
        "pixelRmse",
        "pixelSsim",
        "allocationsBytes",
        "variantCount",
        "archiveBytes",
        "cookMilliseconds",
        "pipelineCount"
    )
    $coveredMetrics = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $reported = @{}
    foreach ($entry in @($Report.scenarios)) {
        $id = [string]$entry.id
        if ([string]::IsNullOrWhiteSpace($id)) {
            $issues.Add("A release-metrics scenario has no id.")
            continue
        }
        if ($reported.ContainsKey($id)) {
            $issues.Add("Duplicate release-metrics scenario '$id'.")
            continue
        }
        $reported[$id] = $entry
    }
    foreach ($entry in $reported.Values) {
        if ([string]$entry.id -cne "engine-npr-golden" -and
            $entry.metrics -is [System.Collections.IDictionary] -and
            ($entry.metrics.Contains("pixelRmse") -or $entry.metrics.Contains("pixelSsim"))) {
            $issues.Add("Engine golden pixel metrics may only be reported by 'engine-npr-golden', not '$($entry.id)'.")
        }
    }

    $probesById = @{}
    foreach ($probe in @($Probes.scenarios)) {
        $id = [string]$probe.id
        if ([string]::IsNullOrWhiteSpace($id)) {
            if ($probe.required -eq $true) {
                $issues.Add("A required probe has no id.")
            }
            continue
        }
        if ($probesById.ContainsKey($id)) {
            $issues.Add("Duplicate probe manifest scenario '$id'.")
            continue
        }
        $probesById[$id] = $probe
    }

    foreach ($id in $requiredScenarioIds) {
        if (-not $probesById.ContainsKey($id)) {
            $issues.Add("Required scenario '$id' is omitted from the probe manifest.")
            continue
        }
        if ($probesById[$id].required -isnot [bool] -or !$probesById[$id].required) {
            $issues.Add("Required scenario '$id' must be marked required.")
        }
    }

    foreach ($probe in @($Probes.scenarios)) {
        $id = [string]$probe.id
        if ([string]::IsNullOrWhiteSpace($id) -or $probe.required -ne $true) {
            continue
        }
        if (-not $reported.ContainsKey($id)) {
            $issues.Add("Required scenario '$id' has no release-metrics result.")
            continue
        }

        $result = $reported[$id]
        if ($result.status -cne "passed") {
            $issues.Add("Required scenario '$id' status is '$($result.status)', not 'passed'.")
        }
        if ([string]::IsNullOrWhiteSpace([string]$probe.runner)) {
            $issues.Add("Required scenario '$id' declares no required runner.")
        } elseif ([string]$result.runner -cne [string]$probe.runner) {
            $issues.Add("Required scenario '$id' ran on '$($result.runner)', expected '$($probe.runner)'.")
        }

        if (-not ($probe.metrics -is [System.Collections.IEnumerable]) -or $probe.metrics -is [string]) {
            $issues.Add("Required scenario '$id' has no metric list.")
            continue
        }

        $scenarioBudgets = $null
        if ($Budgets.scenarios -is [System.Collections.IDictionary] -and $Budgets.scenarios.Contains($id)) {
            $scenarioBudgets = $Budgets.scenarios[$id]
        }
        foreach ($metric in @($probe.metrics)) {
            $metricName = [string]$metric
            if ([string]::IsNullOrWhiteSpace($metricName)) {
                $issues.Add("Required scenario '$id' contains an empty metric name.")
                continue
            }
            if ($metricName -notin $requiredMetrics) {
                $issues.Add("Required scenario '$id' declares unsupported metric '$metricName'.")
                continue
            }
            if ($metricName -in @("pixelRmse", "pixelSsim") -and $id -cne "engine-npr-golden") {
                $issues.Add("Engine golden metric '$id.$metricName' must come from 'engine-npr-golden'.")
                continue
            }
            [void]$coveredMetrics.Add($metricName)
            if ($result.metrics -isnot [System.Collections.IDictionary] -or
                -not $result.metrics.Contains($metricName) -or
                -not (Test-ReleaseMetricValue $metricName $result.metrics[$metricName])) {
                $issues.Add("Required metric '$id.$metricName' is absent or not a valid finite value.")
                continue
            }
            if ($scenarioBudgets -isnot [System.Collections.IDictionary] -or
                -not $scenarioBudgets.Contains($metricName)) {
                $issues.Add("No reviewed regression budget exists for '$id.$metricName'.")
                continue
            }

            $budget = $scenarioBudgets[$metricName]
            if (-not (Test-ReleaseMetricNumber $budget.baseline) -or
                -not (Test-ReleaseMetricNumber $budget.maxRegression) -or
                [double]$budget.maxRegression -lt 0 -or
                $budget.direction -notin @("lower", "higher")) {
                $issues.Add("Budget '$id.$metricName' must define numeric baseline, non-negative maxRegression, and direction lower or higher.")
                continue
            }
            $expectedDirection = if ($metricName -ceq "pixelSsim") { "higher" } else { "lower" }
            if ($budget.direction -cne $expectedDirection) {
                $issues.Add("Budget '$id.$metricName' must use direction '$expectedDirection'.")
                continue
            }
            if (-not (Test-ReleaseMetricValue $metricName $budget.baseline)) {
                $issues.Add("Budget '$id.$metricName' has an invalid baseline.")
                continue
            }

            $observed = [double]$result.metrics[$metricName]
            $baseline = [double]$budget.baseline
            $regression = if ($budget.direction -ceq "lower") {
                $observed - $baseline
            } else {
                $baseline - $observed
            }
            if ($regression -gt [double]$budget.maxRegression) {
                $issues.Add("Metric '$id.$metricName' regressed by $regression; reviewed budget is $($budget.maxRegression).")
            }
        }
    }

    foreach ($metricName in $requiredMetrics) {
        if (-not $coveredMetrics.Contains($metricName)) {
            $issues.Add("No required release probe measures '$metricName'.")
        }
    }

    [pscustomobject]@{
        Passed = ($issues.Count -eq 0)
        Issues = @($issues)
    }
}

function Test-ReleaseMetricNumber {
    param([AllowNull()] $Value)

    if ($null -eq $Value) {
        return $false
    }
    $typeCode = [System.Type]::GetTypeCode($Value.GetType())
    if ($typeCode -notin @(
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
    )) {
        return $false
    }
    return [double]::IsFinite([double]$Value)
}

function Test-ReleaseMetricValue {
    param(
        [string] $MetricName,
        [AllowNull()] $Value
    )

    if (-not (Test-ReleaseMetricNumber $Value)) {
        return $false
    }
    $number = [double]$Value
    if ($number -lt 0) {
        return $false
    }
    if ($number -eq 0 -and $MetricName -in @("variantCount", "archiveBytes", "pipelineCount", "cookMilliseconds")) {
        return $false
    }
    if ($MetricName -ceq "pixelSsim" -and $number -gt 1) {
        return $false
    }
    if ($MetricName -in @("allocationsBytes", "variantCount", "archiveBytes", "pipelineCount") -and
        $number -ne [math]::Truncate($number)) {
        return $false
    }
    return $true
}

Export-ModuleMember -Function Get-ReleaseMetricsGateResult

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '..\..\scripts\ReleaseMetrics.psm1') -Force

function Assert-Equal($Expected, $Actual, [string] $Message) {
    if ($Expected -ne $Actual) {
        throw "$Message Expected '$Expected', got '$Actual'."
    }
}

$scenarioMetrics = [ordered]@{
    'clayface-rest' = @('allocationsBytes', 'pipelineCount', 'variantCount', 'archiveBytes', 'cookMilliseconds')
    'clayface-stretch-pin' = @('allocationsBytes', 'pipelineCount')
    'clayface-look-modes' = @('allocationsBytes', 'pipelineCount')
    'animated-material' = @('allocationsBytes', 'variantCount', 'pipelineCount')
    'mixed-capability-compute' = @('allocationsBytes', 'variantCount', 'archiveBytes', 'cookMilliseconds', 'pipelineCount')
    'browser-fixtures' = @('variantCount', 'archiveBytes', 'cookMilliseconds')
    'engine-npr-golden' = @('pixelRmse', 'pixelSsim')
}
$runnerByScenario = @{
    'clayface-rest' = 'windows-native'
    'clayface-stretch-pin' = 'windows-native'
    'clayface-look-modes' = 'windows-native'
    'animated-material' = 'windows-d3d12-warp'
    'mixed-capability-compute' = 'windows-native'
    'browser-fixtures' = 'browser-webgpu'
    'engine-npr-golden' = 'windows-d3d12-warp'
}
$values = @{
    pixelRmse = 1.5
    pixelSsim = 0.98
    allocationsBytes = 100
    variantCount = 2
    archiveBytes = 1024
    cookMilliseconds = 10
    pipelineCount = 3
}

$probes = @{
    formatVersion = 1
    scenarios = @(
        foreach ($scenario in $scenarioMetrics.GetEnumerator()) {
            @{
                id = $scenario.Key
                required = $true
                runner = $runnerByScenario[$scenario.Key]
                metrics = $scenario.Value
            }
        }
    )
}
$report = @{
    formatVersion = 1
    scenarios = @(
        foreach ($scenario in $scenarioMetrics.GetEnumerator()) {
            $metrics = @{}
            foreach ($metric in $scenario.Value) {
                $metrics[$metric] = $values[$metric]
            }
            @{
                id = $scenario.Key
                runner = $runnerByScenario[$scenario.Key]
                status = 'passed'
                metrics = $metrics
            }
        }
    )
}
$budgets = @{
    formatVersion = 1
    reviewed = $true
    scenarios = @{}
}
foreach ($scenario in $scenarioMetrics.GetEnumerator()) {
    $budgets.scenarios[$scenario.Key] = @{}
    foreach ($metric in $scenario.Value) {
        $direction = if ($metric -ceq 'pixelSsim') { 'higher' } else { 'lower' }
        $budgets.scenarios[$scenario.Key][$metric] = @{
            baseline = $values[$metric]
            maxRegression = if ($metric -ceq 'pixelSsim') { 0.01 } else { 10 }
            direction = $direction
        }
    }
}

$atBudget = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $true $atBudget.Passed 'Values at reviewed regression budgets should pass.'

$animated = $report.scenarios | Where-Object id -eq 'animated-material'
$animated.metrics.allocationsBytes = 111
$overBudget = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $overBudget.Passed 'A lower-is-better metric over budget should fail.'

$animated.metrics.allocationsBytes = 100
$golden = $report.scenarios | Where-Object id -eq 'engine-npr-golden'
$golden.metrics.pixelSsim = 0.96
$ssimRegression = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $ssimRegression.Passed 'A higher-is-better metric over budget should fail.'

$golden.metrics.pixelSsim = 0.98
$animated.runner = 'different-runner'
$wrongRunner = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $wrongRunner.Passed 'A required scenario on the wrong runner must not pass.'

$animated.runner = $runnerByScenario['animated-material']
$animated.metrics.allocationsBytes = '100'
$numericString = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $numericString.Passed 'Numeric strings must not pass as measured numbers.'

$animated.metrics.allocationsBytes = 100
$animated.metrics.pipelineCount = 0
$noPipeline = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $noPipeline.Passed 'A skipped draw must not look like a pipeline count improvement.'
$animated.metrics.pipelineCount = $values.pipelineCount
$clayFaceRest = $report.scenarios | Where-Object id -eq 'clayface-rest'
$clayFaceRest.metrics.pixelRmse = 0.5
$wrongPixelSource = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $wrongPixelSource.Passed 'Game image metrics must not stand in for ADR-0033 engine golden metrics.'
$clayFaceRest.metrics.Remove('pixelRmse')

$animated.metrics.allocationsBytes = 100
$report.scenarios = @($report.scenarios | Where-Object id -ne 'clayface-stretch-pin')
$omittedScenario = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $omittedScenario.Passed 'Omitting a required scenario must block the release gate.'

$report.scenarios = @(
    foreach ($scenario in $scenarioMetrics.GetEnumerator()) {
        $metrics = @{}
        foreach ($metric in $scenario.Value) {
            $metrics[$metric] = $values[$metric]
        }
        @{
            id = $scenario.Key
            runner = $runnerByScenario[$scenario.Key]
            status = 'passed'
            metrics = $metrics
        }
    }
)
$budgets.reviewed = $false
$unreviewed = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $unreviewed.Passed 'Unreviewed budgets must block the release gate.'

$budgets.reviewed = 'true'
$stringReview = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $stringReview.Passed 'A string must not be accepted as a review decision.'

$budgets.reviewed = $true
$mixed = $report.scenarios | Where-Object id -eq 'mixed-capability-compute'
$mixed.status = 'skipped'
$missingRunner = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $missingRunner.Passed 'A skipped or absent required runner must not pass.'

$probes.scenarios = @()
$emptyManifest = Get-ReleaseMetricsGateResult -Probes $probes -Report $report -Budgets $budgets
Assert-Equal $false $emptyManifest.Passed 'An empty probe manifest must not pass.'

Write-Output 'Release metrics budget tests passed.'

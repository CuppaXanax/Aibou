#requires -Version 7.2
[CmdletBinding()]
param([ValidateRange(1, 100)][int]$Iterations = 10)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$results = Join-Path $root 'artifacts\stress'
$scenarios = @{
    Unit = @(
        'LevelStreamer_', 'Lockstep_Fix64Determinism_', 'UdpNetTransport_RealLoopback_', 'DisplayListReplayAllocatesNothingAfterWarmup',
        'WarmedTypedTimelineSamplingAllocatesNothing', 'RepeatedMovieDrawHasZeroWarmedAllocations',
        'CancellationPreservesManifestAndAllowsResume', 'BorrowedCaptureCallbackCanReenterBufferAndDoesNotBlockReceiverDisposal'
    )
    Integration = @(
        'EntityOwnedLifetimes_100Resets_', 'DisposingOneHostKeepsOtherPhysicsWorldUsable', 'ProductionHosts_',
        'PreparedGpuLayersReuseUploadsRenderPixelsAndRetireThroughRHIFence', 'FixedStepReplayRestoresCheckpointAndMatchesSequentialEvaluation',
        'StereoDialogueWindowsStayAlignedAcrossFractionalCutsAndSeeks'
    )
}
foreach ($suite in $scenarios.Keys) {
    $filter = ($scenarios[$suite] | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
    for ($i = 1; $i -le $Iterations; $i++) {
        $report = "$suite-$i.trx"
        $path = Join-Path $results $report
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
        dotnet test "$root\tests\Aibou.${suite}Tests" -c Release --no-build --filter $filter `
            --blame-hang-timeout 3m --results-directory $results --logger "trx;LogFileName=$report"
        if ($LASTEXITCODE) { throw "Stress run $suite $i failed." }
        [xml]$run = Get-Content -LiteralPath $path -Raw
        $passed = $run.TestRun.Results.UnitTestResult | Where-Object outcome -eq 'Passed'
        foreach ($scenario in $scenarios[$suite]) {
            if (!($passed.testName -like "*.$scenario*")) { throw "No passing test for $scenario in $report." }
        }
    }
}

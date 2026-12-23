[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $FixtureRoot,

    [ValidateSet('all-native', 'animated-material', 'mixed-capability-compute', 'engine-npr-golden')]
    [string] $Scenario = 'all-native'
)

$ErrorActionPreference = 'Stop'
$resolvedRoot = [System.IO.Path]::GetFullPath($FixtureRoot)
New-Item -ItemType Directory -Path $resolvedRoot -Force | Out-Null

$filter = switch ($Scenario) {
    'animated-material' {
        'FullyQualifiedName~ReleaseEvidenceE2ETests.AnimatedMaterial_UpdatesWarmInstancesWithoutAddingVariants'
    }
    'mixed-capability-compute' {
        'FullyQualifiedName~ReleaseEvidenceE2ETests.MixedCapabilityCompute_SelectsAndExecutesDeclaredFallbacks'
    }
    'engine-npr-golden' {
        'FullyQualifiedName~NprGoldenE2ETests.FaceAndHairCloseUp_MatchesGoldensAtRestAndAfterHeadTurn'
    }
    default {
        'FullyQualifiedName~ReleaseEvidenceE2ETests|FullyQualifiedName~NprGoldenE2ETests'
    }
}

$hadPreviousRoot = Test-Path Env:AIBOU_RELEASE_FIXTURE_ROOT
$previousRoot = $env:AIBOU_RELEASE_FIXTURE_ROOT
try {
    $env:AIBOU_RELEASE_FIXTURE_ROOT = $resolvedRoot
    $project = Join-Path $PSScriptRoot '..\tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj'
    & dotnet test $project --configuration Release --filter $filter
    if ($LASTEXITCODE -ne 0) {
        throw "Release probe tests failed with exit code $LASTEXITCODE."
    }

    $expectedScenarios = switch ($Scenario) {
        'animated-material' { @('animated-material') }
        'mixed-capability-compute' { @('mixed-capability-compute') }
        'engine-npr-golden' { @('engine-npr-golden') }
        default { @('animated-material', 'mixed-capability-compute', 'engine-npr-golden') }
    }
    foreach ($id in $expectedScenarios) {
        $path = Join-Path $resolvedRoot "artifacts\$id\verify.json"
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Probe '$id' did not produce required evidence at '$path'."
        }
    }
} finally {
    if ($hadPreviousRoot) {
        $env:AIBOU_RELEASE_FIXTURE_ROOT = $previousRoot
    } else {
        Remove-Item Env:AIBOU_RELEASE_FIXTURE_ROOT -ErrorAction SilentlyContinue
    }
}

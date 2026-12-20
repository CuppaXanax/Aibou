param([switch]$ValidateOnly)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$editorConfig = Get-Content (Join-Path $root '.editorconfig') -Raw
$buildProps = Get-Content (Join-Path $root 'src\Directory.Build.props') -Raw
$baseline = Get-Content (Join-Path $PSScriptRoot '..\tools\Aibou.Analyzers\policy-literal-baseline.json') -Raw | ConvertFrom-Json
$baselinePath = Join-Path $PSScriptRoot '..\tools\Aibou.Analyzers\policy-literal-baseline.txt'
$entries = Get-Content $baselinePath | Where-Object { $_ -and -not $_.StartsWith('#') }
$seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

foreach ($rule in @('AIBOU072', 'AIBOU073')) {
    if ($editorConfig -notmatch "(?ms)^\[src/\*\*/\*\.cs\]\s*.*?^dotnet_diagnostic\.$rule\.severity = error\s*$") {
        throw "$rule must be an error in src/**/*.cs."
    }

    if ($editorConfig -notmatch "(?ms)^\[tests/\*\*/\*\.cs\]\s*.*?^dotnet_diagnostic\.$rule\.severity = none\s*$") {
        throw "$rule test fixtures must not affect the production baseline."
    }

    if ($editorConfig -match "(?ms)^\[src/world/Aibou\.World/\*\*/\*\.cs\]\s*.*?^dotnet_diagnostic\.$rule\.severity = none\s*$") {
        throw "$rule must include Aibou.World sources."
    }
}

if ($buildProps -notmatch [regex]::Escape('Aibou.Analyzers\policy-literal-baseline.txt') -or
    $buildProps -notmatch [regex]::Escape('Aibou.Analyzers.csproj') -or
    $buildProps -notmatch [regex]::Escape('<CompilerVisibleProperty Include="RepositoryRoot" />')) {
    throw 'Production source builds must load the analyzer, baseline, and repository-root option.'
}

if ($baseline.baselineFile -ne 'policy-literal-baseline.txt' -or $baseline.scope -ne 'all src/**/*.cs including src/world/Aibou.World/**/*.cs' -or $baseline.policy -ne 'Relative path, rule, syntax/context fingerprint, and occurrence count; new identities or excess occurrences fail the build.') {
    throw 'Analyzer baseline metadata does not match the production source scope.'
}

foreach ($entry in $entries) {
    $fields = $entry.Split('|')
    if ($fields.Count -ne 4 -or $fields[0] -notmatch '^src/.+\.cs$' -or $fields[1] -notin @('AIBOU072', 'AIBOU073') -or $fields[2] -notmatch '^[0-9a-fA-F]{64}$' -or $fields[3] -notmatch '^[1-9]\d*$') {
        throw "Invalid analyzer baseline entry: $entry"
    }

    if (-not $seen.Add("$($fields[0].ToLowerInvariant())|$($fields[1])|$($fields[2].ToLowerInvariant())")) {
        throw "Duplicate analyzer baseline entry: $entry"
    }
}

Write-Host "AIBOU072/AIBOU073 are build errors across all production sources; validated $($entries.Count) fingerprinted baseline identities."

if (-not $ValidateOnly) {
    & dotnet build (Join-Path $root 'Aibou.slnx') -c Release -m:2 -warnaserror
    if ($LASTEXITCODE -ne 0) {
        throw 'Full source build failed while comparing analyzer findings against the baseline.'
    }
}

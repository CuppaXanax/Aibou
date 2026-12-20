$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$editorConfig = Get-Content (Join-Path $root '.editorconfig') -Raw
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

    if ($editorConfig -notmatch "(?ms)^\[src/world/Aibou\.World/\*\*/\*\.cs\]\s*.*?^dotnet_diagnostic\.$rule\.severity = none\s*$") {
        throw "$rule must remain excluded from ECS sources."
    }
}

if ($baseline.baselineFile -ne 'policy-literal-baseline.txt' -or $baseline.scope -ne 'src/**/*.cs excluding src/world/Aibou.World/**/*.cs' -or $baseline.policy -ne 'Per-file diagnostic counts; new findings fail the build.') {
    throw 'Analyzer baseline metadata does not match the production source scope.'
}

foreach ($entry in $entries) {
    $fields = $entry.Split('|')
    if ($fields.Count -ne 3 -or $fields[0] -notmatch '^src/.+\.cs$' -or $fields[0] -match '^src/world/Aibou\.World/' -or $fields[1] -notin @('AIBOU072', 'AIBOU073') -or $fields[2] -notmatch '^[1-9]\d*$') {
        throw "Invalid analyzer baseline entry: $entry"
    }

    if (-not $seen.Add("$($fields[0])|$($fields[1])")) {
        throw "Duplicate analyzer baseline entry: $entry"
    }
}

Write-Host "AIBOU072/AIBOU073 are build errors in production sources; validated $($entries.Count) per-file baseline entries."

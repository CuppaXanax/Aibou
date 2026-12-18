<#
.SYNOPSIS
    Installs Aibou's fast local pre-commit checks.
#>
$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$gitHookPath = git -C $repoRoot rev-parse --git-path hooks/pre-commit
if ($LASTEXITCODE) { throw "Cannot locate the repository's pre-commit hook path." }
$hookPath = if ([IO.Path]::IsPathRooted($gitHookPath)) {
    $gitHookPath
} else {
    Join-Path $repoRoot $gitHookPath
}
New-Item -ItemType Directory -Force (Split-Path -Parent $hookPath) | Out-Null

$hookContent = @'
#!/bin/sh
echo "Checking staged formatting and whitespace..."
pwsh -NoProfile -File build.ps1 precommit
exit $?
'@

Set-Content -Path $hookPath -Value $hookContent -NoNewline -Encoding Ascii
Write-Host "[hooks] Installed pre-commit hook at $hookPath"
Write-Host "        (Use 'git commit --no-verify' to bypass when needed.)"

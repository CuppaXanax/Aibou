<#
.SYNOPSIS
    Installs Aibou's local git pre-commit hook backed by scripts/bvt.ps1.
#>
$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$hookPath = Join-Path $repoRoot ".git\hooks\pre-commit"

$hookContent = @'
#!/bin/sh
echo "Running Aibou dual-target BVT (Windows + Web)..."
pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/bvt.ps1
exit $?
'@

Set-Content -Path $hookPath -Value $hookContent -NoNewline -Encoding Ascii
Write-Host "[hooks] Installed pre-commit hook at $hookPath"
Write-Host "        (Use 'git commit --no-verify' to bypass when needed.)"

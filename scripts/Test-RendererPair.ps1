# Run paired xUnit theories on Windows D3D12 and software-only Vulkan, one testhost at a time.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^[a-zA-Z0-9_.]+$')] [string[]] $Cases,
    [Parameter(Mandatory)] [string] $Icd,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$assembly = (Resolve-Path "$PSScriptRoot\..\tests\Aibou.IntegrationTests\bin\Release\net11.0\Aibou.IntegrationTests.dll").Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a fresh evidence directory.' }
if (Get-CimInstance Win32_Process | Where-Object {
    $_.Name -match '^testhost' -or ($_.Name -eq 'dotnet.exe' -and $_.CommandLine -match 'testhost\.dll|vstest\.console\.dll')
}) { throw 'Wait for the running testhost before starting paired acceptance.' }

$manifest = Get-Item -LiteralPath $Icd
$library = (Get-Content -LiteralPath $manifest.FullName -Raw | ConvertFrom-Json).ICD.library_path
if ($manifest.Name -ne 'lvp_icd.x86_64.json' -or [IO.Path]::GetFileName($library) -ne 'vulkan_lvp.dll') {
    throw 'Expected the x64 Mesa lavapipe ICD manifest.'
}
$settings = @{
    VK_DRIVER_FILES = $manifest.FullName
    VK_ICD_FILENAMES = $manifest.FullName
    VK_LOADER_DRIVERS_SELECT = $manifest.Name
    VK_LOADER_LAYERS_DISABLE = '~implicit~'
    VK_LAYER_VALIDATE_SYNC = '1'
    LP_NUM_THREADS = '3'
    AIBOU_CREATIVE_CAPTURES = $null
    AIBOU_VULKAN_TRACE_DIRECTORY = $null
}
if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') {
    $settings.GALLIUM_OVERRIDE_CPU_CAPS = 'sse2'
    $settings.LP_NATIVE_VECTOR_WIDTH = '128'
}
$previous = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    $summary = vulkaninfo --summary
    if ($LASTEXITCODE -or @($summary -match 'deviceType\s+=').Count -ne 1 -or
        !($summary -match 'PHYSICAL_DEVICE_TYPE_CPU') -or !($summary -match 'DRIVER_ID_MESA_LLVMPIPE')) {
        throw 'Vulkan must expose only Mesa llvmpipe.'
    }
    New-Item -ItemType Directory -Path $output | Out-Null
    $summary | Set-Content -LiteralPath "$output\adapter.txt"
    $summary -match 'deviceName'
    $filter = ($Cases | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
    $reference = @()
    foreach ($backend in 'd3d12', 'vulkan') {
        $folder = Join-Path $output $backend
        New-Item -ItemType Directory -Path $folder | Out-Null
        $env:AIBOU_CREATIVE_CAPTURES = $folder
        $arguments = @($assembly, "/TestCaseFilter:($filter)&DisplayName~$backend")
        if ($backend -eq 'vulkan') {
            $arguments += '/Platform:x64'
            $env:AIBOU_VULKAN_TRACE_DIRECTORY = $folder
        }
        dotnet vstest @arguments '/ListTests' *> "$folder\discovery.txt"
        if ($LASTEXITCODE) { throw "Discovery failed: $folder\discovery.txt" }
        $tests = @(Get-Content -LiteralPath "$folder\discovery.txt" | Where-Object { $_ -match '^\s+Aibou\.IntegrationTests\.' })
        if (!$tests.Count -or ($tests -notmatch "`"$backend`"")) { throw "Unexpected $backend discovery: $folder" }
        foreach ($case in $Cases) {
            if (!($tests -like "*$case*")) { throw "Missing $backend test: $case" }
        }
        $names = $tests -replace "`"$backend`"", '"backend"'
        if ($backend -eq 'd3d12') {
            $reference = $names
        } elseif (Compare-Object $reference $names) {
            throw "Backend test cases differ. Compare discovery.txt files under $output."
        }
        dotnet vstest @arguments "/ResultsDirectory:$folder" '/Logger:trx;LogFileName=results.trx' `
            '/Logger:console;verbosity=detailed' -- RunConfiguration.TestSessionTimeout=900000 `
            xUnit.ParallelizeTestCollections=false *> "$folder\run.txt"
        if ($LASTEXITCODE) { throw "Test failure: $folder\run.txt" }
        [xml]$trx = Get-Content -LiteralPath "$folder\results.trx" -Raw
        $counts = $trx.TestRun.ResultSummary.Counters
        if ([int]$counts.total -ne $tests.Count -or [int]$counts.passed -ne $tests.Count) {
            throw "Skipped or missing tests: $folder\results.trx"
        }
        if ($tests -like '*RenderGraphCaptureGpuTests.CaptureRealRendererFrame*') {
            dotnet run --file "$PSScriptRoot\Compare-RenderProfiles.cs" -c Release -- `
                "$folder\profile-$backend.json" --min-samples 32 --limit dropped:max=0 `
                --limit pipeline.misses:max=0 *> "$folder\profile.txt"
            if ($LASTEXITCODE) { throw "Renderer profile gate failed: $folder\profile.txt" }
        }
        Write-Output "${backend}: $($tests.Count) passed"
    }

    $submitted = 0
    foreach ($log in Get-ChildItem -LiteralPath "$output\vulkan" -Filter 'vulkan-*.log') {
        if (Select-String -LiteralPath $log.FullName -Pattern ' validation .*result=4096|SYNC-HAZARD|submit-return .*result=-' -Quiet) {
            throw "Vulkan error: $($log.FullName)"
        }
        if (Select-String -LiteralPath $log.FullName -SimpleMatch ' vkQueueSubmit2' -Quiet) {
            if (!(Select-String -LiteralPath $log.FullName -Pattern ' adapter .*llvmpipe' -Quiet) -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch ' validation-active ' -Quiet)) {
                throw "Missing Mesa or validation evidence: $($log.FullName)"
            }
            $submitted++
        }
    }
    if (!$submitted) { throw 'No traced Vulkan submissions.' }
    Write-Output "Validated Mesa traces: $submitted. Evidence: $output"
}
finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key])
    }
}

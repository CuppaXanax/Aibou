# Requires an x64 .NET runtime (DOTNET_ROOT_X64 on ARM64), Vulkan SDK and Mesa lavapipe.
# Run after building Aibou.IntegrationTests in Release. Software timings are not GPU budgets.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Icd,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$manifest = Get-Item -LiteralPath $Icd
$library = (Get-Content $manifest.FullName -Raw | ConvertFrom-Json).ICD.library_path
if ($manifest.Name -ne 'lvp_icd.x86_64.json' -or [IO.Path]::GetFileName($library) -ne 'vulkan_lvp.dll') {
    throw 'Expected the x64 Mesa lavapipe ICD manifest.'
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a fresh output directory.' }
$assembly = Resolve-Path "$PSScriptRoot\..\tests\Aibou.IntegrationTests\bin\Release\net11.0\Aibou.IntegrationTests.dll"
$settings = @{
    VK_DRIVER_FILES = $manifest.FullName
    VK_ICD_FILENAMES = $manifest.FullName
    VK_LOADER_DRIVERS_SELECT = $manifest.Name
    VK_LOADER_LAYERS_DISABLE = '~implicit~'
    VK_LAYER_VALIDATE_SYNC = '1'
    LP_NUM_THREADS = '3'
    AIBOU_VULKAN_TRACE_DIRECTORY = $output
    AIBOU_CREATIVE_CAPTURES = $output
}
if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') {
    # Avoid AVX instructions emitted by the x64 LLVM JIT under Windows emulation.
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
    $summary -match 'deviceName'
    $filter = '(FullyQualifiedName~CharacterPortraitGpuTests&DisplayName~vulkan)|FullyQualifiedName~VulkanPortraitReadback'
    dotnet vstest $assembly.Path '/Platform:x64' "/TestCaseFilter:$filter" `
        -- RunConfiguration.TestSessionTimeout=300000
    if ($LASTEXITCODE) { throw 'Vulkan portrait failed.' }
    $logs = Get-ChildItem $output -Filter 'vulkan-*.log'
    $render = @($logs | Where-Object { Select-String -Path $_.FullName -SimpleMatch 'hdr-readback-complete' -Quiet })
    if ($render.Count -ne 1 -or !(Select-String $render[0].FullName -Pattern ' adapter .*llvmpipe' -Quiet) -or
        !(Select-String -Path $render[0].FullName -SimpleMatch 'validation-active' -Quiet) -or
        (Select-String -Path $logs.FullName -Pattern ' validation .*result=4096|SYNC-HAZARD' -Quiet) -or
        !(Test-Path "$output\character-portrait-contact-sheet-vulkan.png")) {
        throw "Missing CPU portrait evidence or Vulkan validation failure: $output"
    }
}
finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key])
    }
}

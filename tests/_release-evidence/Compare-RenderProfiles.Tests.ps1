$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tool = Join-Path $PSScriptRoot '..\..\scripts\Compare-RenderProfiles.cs'
$current = [IO.Path]::GetTempFileName()
$baseline = [IO.Path]::GetTempFileName()

function Check([int] $Expected, [string[]] $Options) {
    $output = dotnet run --no-build --file $tool -c Release -- $current @Options 2>&1
    if ($LASTEXITCODE -ne $Expected) {
        throw "Expected $Expected, got $LASTEXITCODE for $Options : $output"
    }
}

try {
    dotnet run --file $tool -c Release -- --help | Out-Null
    if ($LASTEXITCODE) { throw 'Comparison tool did not build.' }
    $profile = @{
        version = 1; scenario = 'sweep'; backend = 'test'; width = 320; height = 180
        frames = @(1..100 | ForEach-Object {
            @{ index = $_; 'cpu.ms' = $_; 'gpu.ms' = 0; 'cpu.ms/Graphics/0/1/Sky' = 2
               'gpu.ms/Graphics/0/1/Sky' = 0; 'gpu.ms/Compute/0/2/Grid' = $null }
        })
    }
    $profile | ConvertTo-Json -Depth 4 | Set-Content $baseline
    $profile.frames[94]['cpu.ms'] = 120
    $profile | ConvertTo-Json -Depth 4 | Set-Content $current
    Check 0 @('--limit','cpu.ms:p95=96','--limit','cpu.ms/Graphics/0/1/Sky:max=2','--baseline',$baseline,'--regression','cpu.ms:p95=2')
    Check 1 @('--baseline',$baseline,'--regression','cpu.ms:p95=1')
    Check 1 @('--limit','cpu.ms:p99=99')
    Check 1 @('--limit','gpu.ms:p50=20')
    Check 0 @('--limit','gpu.ms/Graphics/0/1/Sky:max=0')
    Check 1 @('--limit','gpu.ms/Compute/0/2/Grid:max=0')
    Check 1 @('--limit','cpu.ms:max=200','--min-samples','101')
    Check 2 @('--limit','cpu.ms:p95=NaN')
    $profile.backend = 'other'
    $profile | ConvertTo-Json -Depth 4 | Set-Content $current
    Check 2 @('--baseline',$baseline)
    Write-Output 'Render profile gates passed.'
}
finally {
    Remove-Item -LiteralPath $current, $baseline
}

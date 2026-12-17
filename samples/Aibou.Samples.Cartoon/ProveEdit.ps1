param([Parameter(Mandatory)][string]$Document, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $Document).Path
$edited = [IO.Path]::ChangeExtension($source, 'retimed.json')
if (Test-Path -LiteralPath $edited) { throw "Already exists: $edited" }
function Invoke-Cartoon {
    dotnet run --no-build -c Release --project $PSScriptRoot -- @args
    if ($LASTEXITCODE) { throw "Cartoon command failed: $args" }
}
function Get-Frames {
    $frames = @{}
    Get-ChildItem -LiteralPath $OutputDirectory -File -Filter '*.png' -Recurse | ForEach-Object {
        $frames[$_.FullName] = @($_.LastWriteTimeUtc.Ticks, (Get-FileHash -LiteralPath $_.FullName).Hash)
    }
    return $frames
}
Invoke-Cartoon render $source $OutputDirectory
$before = Get-Frames
$audioHash = (Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'dialogue.wav')).Hash
$movie = Join-Path $OutputDirectory 'movie.mp4'
$original = Join-Path $OutputDirectory 'original.mp4'
Copy-Item -LiteralPath $movie -Destination $original
Copy-Item -LiteralPath $source -Destination $edited
Invoke-Cartoon retime $edited answer lead motion reaction 48
Invoke-Cartoon render $edited $OutputDirectory
$after = Get-Frames
if ((Get-FileHash -LiteralPath $movie).Hash -eq (Get-FileHash -LiteralPath $original).Hash) { throw 'Movie did not change' }
if ((Get-FileHash -LiteralPath (Join-Path $OutputDirectory 'dialogue.wav')).Hash -ne $audioHash) { throw 'Audio changed' }
if ($before.Count -ne $after.Count) { throw 'Frame inventory changed' }
$changed = 0
$reused = 0
foreach ($path in $before.Keys) {
    if (!$after.ContainsKey($path)) { throw "Missing frame: $path" }
    if ($path -match '[\\/]0003-answer[\\/]') {
        if ($before[$path][1] -ne $after[$path][1]) { $changed++ }
    } else {
        if ($before[$path][0] -ne $after[$path][0] -or $before[$path][1] -ne $after[$path][1]) {
            throw "Unexpected write outside answer: $path"
        }
        $reused++
    }
}
if (!$changed -or !$reused) { throw 'Expected both changed and reused frames' }
"Changed pixels in $changed answer frames; reused $reused other frames without rewriting."

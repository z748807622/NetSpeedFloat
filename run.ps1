$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'

$needsBuild = -not (Test-Path -LiteralPath $exe)
if (-not $needsBuild) {
    $exeTime = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
    $newerSources = Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter *.cs |
        Where-Object { $_.LastWriteTimeUtc -gt $exeTime }
    if ($newerSources) {
        $needsBuild = $true
    }
}

if ($needsBuild) {
    & (Join-Path $root 'build.ps1') -SkipTests
}

Start-Process -FilePath $exe
Write-Host 'NetSpeedFloat started. Use the tray icon menu to exit.'

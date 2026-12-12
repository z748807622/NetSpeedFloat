[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$docs = Join-Path $root 'docs'

New-Item -ItemType Directory -Force -Path $dist, $docs | Out-Null

$cscCandidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) {
    throw 'The in-box .NET Framework C# compiler (csc.exe) was not found.'
}

$references = @(
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll'
)

$commonArgs = @('/nologo', '/codepage:65001', '/optimize+', '/platform:anycpu') + $references

$appSources = @(
    'Program.cs',
    'WidgetForm.cs',
    'AppearanceForm.cs',
    'RowSettingsForm.cs',
    'SpeedSampler.cs',
    'SpeedFormat.cs',
    'SpeedRow.cs',
    'WidgetLayout.cs',
    'WaveGeometry.cs',
    'WidgetPalette.cs',
    'Strings.cs',
    'Settings.cs',
    'WidgetGeometry.cs',
    'NativeMethods.cs'
) | ForEach-Object { Join-Path $src $_ }

$appExe = Join-Path $dist 'NetSpeedFloat.exe'
$appArgs = $commonArgs + @(
    '/target:winexe',
    ('/win32manifest:' + (Join-Path $src 'app.manifest')),
    ('/out:' + $appExe)
) + $appSources

Write-Host 'Compiling NetSpeedFloat.exe ...'
& $csc $appArgs
if ($LASTEXITCODE -ne 0) {
    throw ('Application build failed with exit code ' + $LASTEXITCODE)
}

$testSources = @(
    'SelfTest.cs',
    'SpeedSampler.cs',
    'SpeedFormat.cs',
    'SpeedRow.cs',
    'WidgetLayout.cs',
    'WaveGeometry.cs',
    'WidgetPalette.cs',
    'Strings.cs',
    'Settings.cs',
    'WidgetGeometry.cs'
) | ForEach-Object { Join-Path $src $_ }

$testExe = Join-Path $dist 'NetSpeedFloat.SelfTest.exe'
$testArgs = $commonArgs + @(
    '/target:exe',
    ('/out:' + $testExe)
) + $testSources

Write-Host 'Compiling NetSpeedFloat.SelfTest.exe ...'
& $csc $testArgs
if ($LASTEXITCODE -ne 0) {
    throw ('Self-test build failed with exit code ' + $LASTEXITCODE)
}

if (-not $SkipTests) {
    Write-Host 'Running self-tests ...'
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw ('Self-tests failed with exit code ' + $LASTEXITCODE)
    }
}

Write-Host ''
Write-Host ('Application : ' + $appExe)
Write-Host ('Self-test   : ' + $testExe)
Write-Host 'Build completed.'

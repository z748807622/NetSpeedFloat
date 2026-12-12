[CmdletBinding()]
param(
    [int]$WaitSeconds = 45
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class F {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int m);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'
$preview = Join-Path $root 'docs\preview.png'

$working = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$left = $working.Right - 244 - 24
$top = $working.Bottom - 88 - 24

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    Set-Content -LiteralPath $ini -Encoding ASCII -Value @(
        '# NetSpeedFloat settings',
        ('left=' + $left),
        ('top=' + $top),
        'topmost=1',
        'locked=0',
        'width=244',
        'height=88',
        'bgopacity=94',
        'textopacity=100',
        'overallgraph=1',
        '[row0]',
        'label=',
        'all=1',
        'graph=1',
        'adapters='
    )

    $process = [System.Diagnostics.Process]::Start($exe)
    $startCpu = $process.TotalProcessorTime
    $startTime = [DateTime]::UtcNow

    Write-Host ('warming up for ' + $WaitSeconds + ' s ...')
    Start-Sleep -Seconds $WaitSeconds

    $process.Refresh()
    $elapsed = ([DateTime]::UtcNow - $startTime).TotalSeconds
    $cpuDelta = ($process.TotalProcessorTime - $startCpu).TotalSeconds
    $cores = [Environment]::ProcessorCount
    $cpuPercent = 100.0 * $cpuDelta / ($elapsed * $cores)
    Write-Host ('cpu: {0:N2}% of one core ({1:N2}% total), working set: {2:N1} MB' -f
        (100.0 * $cpuDelta / $elapsed), $cpuPercent, ($process.WorkingSet64 / 1MB))

    # ---- window rect ------------------------------------------------------
    $script:tpid = $process.Id
    $script:found = [IntPtr]::Zero
    $callback = [F+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [F]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [F]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 128
            [F]::GetClassName($hWnd, $class, 128) | Out-Null
            if ($class.ToString() -like '*Window*') { $script:found = $hWnd }
        }
        return $true
    }
    [F]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    $rect = New-Object F+RECT
    [F]::GetWindowRect($script:found, [ref]$rect) | Out-Null
    $w = $rect.R - $rect.L
    $h = $rect.B - $rect.T
    Write-Host ('window: {0}x{1} at {2},{3}' -f $w, $h, $rect.L, $rect.T)

    # ---- preview screenshot ----------------------------------------------
    $pad = 18
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen(0, 0, 0, 0, $bitmap.Size)
    $graphics.Dispose()

    $crop = New-Object System.Drawing.Rectangle -ArgumentList ($rect.L - $pad), ($rect.T - $pad), ($w + 2 * $pad), ($h + 2 * $pad)
    $part = $bitmap.Clone($crop, $bitmap.PixelFormat)
    $part.Save($preview, [System.Drawing.Imaging.ImageFormat]::Png)
    $part.Dispose()
    $bitmap.Dispose()
    Write-Host ('saved ' + $preview)

    # ---- context menu still reachable ------------------------------------
    $screenPoint = New-Object F+RECT
    $lParam = [IntPtr]((($rect.T + 40) -shl 16) -bor (($rect.L + 60) -band 0xFFFF))
    [F]::PostMessage($script:found, 0x007B, $script:found, $lParam) | Out-Null
    Start-Sleep -Milliseconds 900

    $script:menuFound = $false
    $menuCallback = [F+EnumProc]{
        param($hWnd, $lParam2)
        $owner = 0
        [F]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [F]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 128
            [F]::GetClassName($hWnd, $class, 128) | Out-Null
            if ($hWnd -ne $script:found -and $class.ToString() -like '*WindowsForms10*') { $script:menuFound = $true }
        }
        return $true
    }
    [F]::EnumWindows($menuCallback, [IntPtr]::Zero) | Out-Null
    Write-Host ('context menu opened: ' + $script:menuFound)
}
finally {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
}

[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class ST {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, StringBuilder s, int m);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'
$shot = Join-Path $root 'docs\verify\smoke.png'

$backup = $null
if (Test-Path -LiteralPath $ini) {
    $backup = Get-Content -LiteralPath $ini -Raw -Encoding UTF8
}

function Get-Widget([int]$processId) {
    $script:tpid = $processId
    $script:found = [IntPtr]::Zero
    $callback = [ST+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [ST]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [ST]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 200
            [ST]::GetClassName($hWnd, $class, 200) | Out-Null
            $exStyle = [ST]::GetWindowLong($hWnd, -20)
            if ((($exStyle -band 0x00080000) -ne 0) -and $class.ToString() -like '*Window.8.app*') {
                $script:found = $hWnd
            }
        }
        return $true
    }
    [ST]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:found
}

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    $process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2500

    $handle = Get-Widget $process.Id
    if ($handle -eq [IntPtr]::Zero) { throw 'widget window not found' }

    $rect = New-Object ST+RECT
    [ST]::GetWindowRect($handle, [ref]$rect) | Out-Null
    $w = $rect.R - $rect.L
    $h = $rect.B - $rect.T
    Write-Host ('widget: {0}x{1} at {2},{3}' -f $w, $h, $rect.L, $rect.T)

    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $shot) | Out-Null
    $pad = 18
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $cropLeft = [Math]::Max(0, $rect.L - $pad)
    $cropTop = [Math]::Max(0, $rect.T - $pad)
    $cropRight = [Math]::Min($screen.Width, $rect.R + $pad)
    $cropBottom = [Math]::Min($screen.Height, $rect.B + $pad)
    $bitmap = New-Object System.Drawing.Bitmap ($cropRight - $cropLeft), ($cropBottom - $cropTop)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($cropLeft, $cropTop, 0, 0, $bitmap.Size)
    $graphics.Dispose()
    $bitmap.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host ('saved ' + $shot)

    $log = Join-Path $root 'dist\NetSpeedFloat-error.log'
    if (Test-Path -LiteralPath $log) {
        Write-Host 'error log:'
        Get-Content -LiteralPath $log -Tail 10
    } else {
        Write-Host 'error log: none'
    }
}
finally {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    if ($null -ne $backup) {
        [System.IO.File]::WriteAllText($ini, $backup, (New-Object System.Text.UTF8Encoding($false)))
    }
}
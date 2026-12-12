[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class R {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, StringBuilder s, int m);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'

function Get-WidgetRect([int]$processId) {
    $script:tpid = $processId
    $script:found = [IntPtr]::Zero
    $callback = [R+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [R]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [R]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 200
            [R]::GetClassName($hWnd, $class, 200) | Out-Null
            if ($class.ToString() -like '*Window.8.app*') { $script:found = $hWnd }
        }
        return $true
    }
    [R]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    $rect = New-Object R+RECT
    [R]::GetWindowRect($script:found, [ref]$rect) | Out-Null
    return [pscustomobject]@{
        Handle = $script:found
        Left = $rect.L; Top = $rect.T
        Width = $rect.R - $rect.L; Height = $rect.B - $rect.T
    }
}

function Mouse-Down { [R]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120 }
function Mouse-Up { [R]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 250 }
function Move-To([int]$x, [int]$y) { [R]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 150 }

$original = New-Object R+POINT
[R]::GetCursorPos([ref]$original) | Out-Null

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    Set-Content -LiteralPath $ini -Encoding ASCII -Value @(
        'left=460', 'top=300', 'topmost=1', 'locked=0',
        'width=244', 'height=88', 'bgopacity=94', 'textopacity=100'
    )

    $process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2000

    $start = Get-WidgetRect $process.Id
    Write-Host ('start          : {0}x{1} at {2},{3}' -f $start.Width, $start.Height, $start.Left, $start.Top)

    # resize: grab the bottom-right grip and drag +60/+34
    Move-To ($start.Left + $start.Width - 5) ($start.Top + $start.Height - 5)
    Mouse-Down
    Move-To ($start.Left + $start.Width + 55) ($start.Top + $start.Height + 29)
    Start-Sleep -Milliseconds 250
    $resized = Get-WidgetRect $process.Id
    Mouse-Up
    Start-Sleep -Milliseconds 400
    Write-Host ('after resize   : {0}x{1} at {2},{3}' -f $resized.Width, $resized.Height, $resized.Left, $resized.Top)

    $okSize = ($resized.Width -eq $start.Width + 60) -and ($resized.Height -eq $start.Height + 34)

    # move: drag the body up-left by 70/40
    Move-To ($resized.Left + 40) ($resized.Top + 30)
    Mouse-Down
    Move-To ($resized.Left - 30) ($resized.Top - 10)
    Start-Sleep -Milliseconds 200
    Mouse-Up
    Start-Sleep -Milliseconds 400
    $moved = Get-WidgetRect $process.Id
    Write-Host ('after move     : {0}x{1} at {2},{3}' -f $moved.Width, $moved.Height, $moved.Left, $moved.Top)

    $movedX = $resized.Left - $moved.Left
    $movedY = $resized.Top - $moved.Top
    $okMove = ([Math]::Abs($movedX - 70) -le 4) -and ([Math]::Abs($movedY - 40) -le 4)

    $saved = @{}
    foreach ($line in (Get-Content -LiteralPath $ini)) {
        if ($line -match '^(left|top|width|height)=(-?\d+)$') { $saved[$matches[1]] = [int]$matches[2] }
    }
    $okPersist = ($saved['width'] -eq $resized.Width) -and ($saved['height'] -eq $resized.Height)
    $okSavedPosition = ($saved['left'] -eq $moved.Left) -and ($saved['top'] -eq $moved.Top)

    Write-Host ('resize applied : ' + $okSize)
    Write-Host ('size persisted : ' + $okPersist)
    Write-Host ('move applied   : ' + $okMove + (' (moved by {0},{1})' -f $movedX, $movedY))
    Write-Host ('position saved : ' + $okSavedPosition)
}
finally {
    [R]::SetCursorPos($original.X, $original.Y) | Out-Null
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
}
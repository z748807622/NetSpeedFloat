[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class S {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, StringBuilder s, int m);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'
$shot = Join-Path $root 'docs\context-menu.png'

$original = New-Object S+POINT
[S]::GetCursorPos([ref]$original) | Out-Null

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 300

    $working = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $widgetLeft = $working.Right - 244 - 40
    $widgetTop = $working.Bottom - 98 - 360

    Set-Content -LiteralPath $ini -Encoding ASCII -Value @(
        ('left=' + $widgetLeft), ('top=' + $widgetTop), 'topmost=1', 'locked=0',
        'width=244', 'height=98', 'bgopacity=94', 'textopacity=100', 'overallgraph=1'
    )

    $process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2200

    $script:tpid = $process.Id
    $script:widget = [IntPtr]::Zero
    $find = [S+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [S]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [S]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 200
            [S]::GetClassName($hWnd, $class, 200) | Out-Null
            if ($class.ToString() -like '*Window.8.app*') { $script:widget = $hWnd }
        }
        return $true
    }
    [S]::EnumWindows($find, [IntPtr]::Zero) | Out-Null
    $handle = $script:widget
    if ($handle -eq [IntPtr]::Zero) { throw 'widget not found' }

    $rect = New-Object S+RECT
    [S]::GetWindowRect($handle, [ref]$rect) | Out-Null
    Write-Host ('widget: {0}x{1} at {2},{3}' -f ($rect.R - $rect.L), ($rect.B - $rect.T), $rect.L, $rect.T)

    [S]::SetCursorPos(($rect.L + 60), ($rect.T + 40)) | Out-Null
    Start-Sleep -Milliseconds 200
    [S]::PostMessage($handle, 0x0204, [IntPtr]2, [IntPtr]0) | Out-Null
    Start-Sleep -Milliseconds 100
    [S]::PostMessage($handle, 0x0205, [IntPtr]0, [IntPtr]0) | Out-Null
    Start-Sleep -Milliseconds 900
    # move the cursor off the menu so no tooltip covers the items
    [S]::SetCursorPos(20, 20) | Out-Null
    Start-Sleep -Milliseconds 500

    $script:menuRect = New-Object S+RECT
    $findMenu = [S+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [S]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [S]::IsWindowVisible($hWnd) -and $hWnd -ne $script:widget) {
            $class = New-Object System.Text.StringBuilder 200
            [S]::GetClassName($hWnd, $class, 200) | Out-Null
            if ($class.ToString() -like '*WindowsForms10*') {
                $r = New-Object S+RECT
                [S]::GetWindowRect($hWnd, [ref]$r) | Out-Null
                if (($r.R - $r.L) -gt 100) { $script:menuRect = $r }
            }
        }
        return $true
    }
    [S]::EnumWindows($findMenu, [IntPtr]::Zero) | Out-Null

    $pad = 24
    $cropLeft = [Math]::Max(0, [Math]::Min($rect.L, $script:menuRect.L) - $pad)
    $cropTop = [Math]::Max(0, [Math]::Min($rect.T, $script:menuRect.T) - $pad)
    $cropRight = [Math]::Min([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width,
        [Math]::Max($rect.R, $script:menuRect.R) + $pad)
    $cropBottom = [Math]::Min([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height,
        [Math]::Max($rect.B, $script:menuRect.B) + $pad)
    $cropWidth = $cropRight - $cropLeft
    $cropHeight = $cropBottom - $cropTop

    $bitmap = New-Object System.Drawing.Bitmap $cropWidth, $cropHeight
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($cropLeft, $cropTop, 0, 0, $bitmap.Size)
    $graphics.Dispose()
    $bitmap.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host ('saved ' + $shot)
}
finally {
    [S]::SetCursorPos($original.X, $original.Y) | Out-Null
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
}
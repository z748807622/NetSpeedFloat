[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
trap {
    Write-Host ('TRAP: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    exit 1
}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class LT {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, StringBuilder s, int m);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'
$verify = Join-Path $root 'docs\verify'
New-Item -ItemType Directory -Force -Path $verify | Out-Null

$original = New-Object LT+POINT
[LT]::GetCursorPos([ref]$original) | Out-Null

$backup = $null
if (Test-Path -LiteralPath $ini) {
    $backup = Get-Content -LiteralPath $ini -Raw -Encoding UTF8
}

function Get-Windows([int]$processId) {
    $script:tpid = $processId
    $script:found = @()
    $callback = [LT+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [LT]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [LT]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 200
            [LT]::GetClassName($hWnd, $class, 200) | Out-Null
            $rect = New-Object LT+RECT
            [LT]::GetWindowRect($hWnd, [ref]$rect) | Out-Null
            $layered = (([LT]::GetWindowLong($hWnd, -20) -band 0x00080000) -ne 0)
            $script:found += [pscustomobject]@{
                Handle  = $hWnd
                Class   = $class.ToString()
                Layered = $layered
                IsWidget = ($layered -and ($class.ToString() -like '*Window.8.app*'))
                Left    = $rect.L; Top = $rect.T
                Width   = $rect.R - $rect.L; Height = $rect.B - $rect.T
            }
        }
        return $true
    }
    [LT]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:found
}

function Get-Menus([int]$processId, [IntPtr]$widgetHandle) {
    return @(Get-Windows $processId | Where-Object {
        -not $_.Layered -and $_.Handle -ne $widgetHandle -and $_.Class -like '*Window.*.app*' -and $_.Width -gt 80
    } | Sort-Object Top)
}

function Open-Menu($widget) {
    # Synthetic right click at the widget: the menu opens at the widget origin.
    [LT]::SetCursorPos(($widget.Left + 60), ($widget.Top + 40)) | Out-Null
    Start-Sleep -Milliseconds 150
    [LT]::PostMessage($widget.Handle, 0x0204, [IntPtr]2, [IntPtr]0) | Out-Null
    Start-Sleep -Milliseconds 90
    [LT]::PostMessage($widget.Handle, 0x0205, [IntPtr]0, [IntPtr]0) | Out-Null
    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Milliseconds 400
        $menus = @(Get-Menus $widget.ProcessId $widget.Handle)
        if ($menus.Count -gt 0) { return $menus }
    }
    return @()
}

function Click-At([int]$x, [int]$y) {
    [LT]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [LT]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [LT]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 600
}

function Save-Crop($left, $top, $width, $height, $path, [int]$pad = 6) {
    $bmp = New-Object System.Drawing.Bitmap ($width + 2 * $pad), ($height + 2 * $pad)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen(($left - $pad), ($top - $pad), 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host ('saved ' + $path)
}

function Read-Language {
    $lang = @(Get-Content -LiteralPath $ini -Encoding UTF8 | Where-Object { $_ -like 'language=*' })
    if ($lang.Count -eq 0) { return '(missing)' }
    return $lang[0]
}

function Start-Widget([string]$language) {
    Set-Content -LiteralPath $ini -Encoding ASCII -Value @(
        'left=460', 'top=300', 'topmost=1', 'locked=0',
        'width=244', 'height=98', 'bgopacity=94', 'textopacity=100',
        'overallgraph=1', ('language=' + $language)
    )
    $p = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2600
    $w = @(Get-Windows $p.Id) | Where-Object { $_.IsWidget } | Select-Object -First 1
    if (-not $w) { throw 'widget window not found' }
    $w | Add-Member -NotePropertyName ProcessId -NotePropertyValue $p.Id
    return [pscustomobject]@{ Process = $p; Widget = $w }
}

function Show-Submenu($app, $menu) {
    [LT]::SetCursorPos(($menu.Left + 100), ($menu.Top + 86)) | Out-Null
    for ($i = 0; $i -lt 8; $i++) {
        Start-Sleep -Milliseconds 300
        $sub = @(Get-Menus $app.Process.Id $app.Widget.Handle) |
            Where-Object { $_.Handle -ne $menu.Handle -and $_.Width -lt 200 } |
            Select-Object -First 1
        if ($sub) { return $sub }
    }
    return $null
}

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    foreach ($lang in @('zh', 'en')) {
        $app = Start-Widget $lang
        Write-Host ('--- ' + $lang + ' ---')

        $menus = Open-Menu $app.Widget
        $menu = $menus | Where-Object { $_.Width -gt 150 } | Select-Object -First 1
        if (-not $menu) { throw ('menu did not open for ' + $lang) }
        Write-Host ('menu: {0}x{1} at {2},{3}' -f $menu.Width, $menu.Height, $menu.Left, $menu.Top)

        $sub = Show-Submenu $app $menu
        if ($sub) {
            Write-Host ('submenu: {0}x{1} at {2},{3}' -f $sub.Width, $sub.Height, $sub.Left, $sub.Top)
        } else {
            Write-Host 'submenu did not open'
        }

        $cropLeft = $menu.Left - 6
        $cropTop = $menu.Top - 6
        $cropRight = $menu.Left + $menu.Width + 6
        $cropBottom = $menu.Top + $menu.Height + 6
        if ($sub) {
            $cropRight = [Math]::Max($cropRight, $sub.Left + $sub.Width + 6)
            $cropBottom = [Math]::Max($cropBottom, $sub.Top + $sub.Height + 6)
        }
        $bmp = New-Object System.Drawing.Bitmap ($cropRight - $cropLeft), ($cropBottom - $cropTop)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($cropLeft, $cropTop, 0, 0, $bmp.Size)
        $g.Dispose()
        $bmp.Save((Join-Path $verify ('menu-' + $lang + '-sub.png')), [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Write-Host ('saved menu-' + $lang + '-sub.png')

        # pick the other language from the submenu
        if ($sub) {
            if ($lang -eq 'zh') {
                Click-At ($sub.Left + 40) ($sub.Top + 36)
            } else {
                Click-At ($sub.Left + 40) ($sub.Top + 12)
            }
            Start-Sleep -Milliseconds 800
            Write-Host ('language after the click: ' + (Read-Language))
        }

        $app.Process.Kill()
        Start-Sleep -Milliseconds 600
    }
}
finally {
    [LT]::SetCursorPos($original.X, $original.Y) | Out-Null
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    if ($null -ne $backup) {
        [System.IO.File]::WriteAllText($ini, $backup, (New-Object System.Text.UTF8Encoding($false)))
    }
}
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class H {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  [DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, StringBuilder s, int m);
  [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint m, uint k);
  [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X,Y; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'

$original = New-Object H+POINT
[H]::GetCursorPos([ref]$original) | Out-Null

function Get-Windows([int]$processId) {
    $script:tpid = $processId
    $script:rows = @()
    $callback = [H+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [H]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [H]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 200
            [H]::GetClassName($hWnd, $class, 200) | Out-Null
            $r = New-Object H+RECT
            [H]::GetWindowRect($hWnd, [ref]$r) | Out-Null
            $exStyle = [H]::GetWindowLong($hWnd, -20)
            $script:rows += [pscustomobject]@{
                Handle = $hWnd
                Class = $class.ToString()
                IsWidget = ((($exStyle -band 0x00080000) -ne 0) -and $class.ToString() -like '*Window.8.app*')
                Left = $r.L; Top = $r.T
                Width = $r.R - $r.L; Height = $r.B - $r.T
            }
        }
        return $true
    }
    [H]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:rows
}

function Click-At([int]$x, [int]$y) {
    [H]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 180
    [H]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [H]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 450
}

function Open-Menu([int]$x, [int]$y) {
    # A real right click: a synthetic WM_RBUTTONUP opens the menu without mouse capture,
    # which would make the "click outside" case meaningless.
    [H]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 180
    [H]::mouse_event(0x0008, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [H]::mouse_event(0x0010, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 900
}

function Get-MenuWindows([int]$processId, [IntPtr]$widgetHandle) {
    return @(Get-Windows $processId | Where-Object {
        $_.Handle -ne $widgetHandle -and
        $_.Class -like '*Window.*.app*' -and
        $_.Width -gt 150
    })
}

function Save-Shot($left, $top, $width, $height, $path) {
    $bitmap = New-Object System.Drawing.Bitmap $width, $height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($left, $top, 0, 0, $bitmap.Size)
    $graphics.Dispose()
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $total = 0; $count = 0
    for ($y = 4; $y -lt ($height - 4); $y += 3) {
        for ($x = 4; $x -lt ($width - 4); $x += 3) {
            $c = $bitmap.GetPixel($x, $y)
            $total += [int](($c.R + $c.G + $c.B) / 3)
            $count++
        }
    }
    $bitmap.Dispose()
    if ($count -eq 0) { return 0 }
    return [int]($total / $count)
}

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 300

    Set-Content -LiteralPath $ini -Encoding ASCII -Value @(
        'left=460', 'top=300', 'topmost=1', 'locked=0',
        'width=244', 'height=88', 'bgopacity=94', 'textopacity=100', 'overallgraph=1'
    )

    $process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2000

    $widget = Get-Windows $process.Id | Where-Object { $_.IsWidget } | Select-Object -First 1
    Write-Host ('widget: {0}x{1} at {2},{3}' -f $widget.Width, $widget.Height, $widget.Left, $widget.Top)
    $verify = Join-Path $root 'docs\verify'
    New-Item -ItemType Directory -Force -Path $verify | Out-Null
    $before = Save-Shot $widget.Left $widget.Top $widget.Width $widget.Height (Join-Path $verify 'before-hide.png')
    Write-Host ('brightness before hide: ' + $before)

    # hotkeys must be owned by the widget
    $grabH = [H]::RegisterHotKey([IntPtr]::Zero, 901, 0x0003, 0x48)
    if ($grabH) { [H]::UnregisterHotKey([IntPtr]::Zero, 901) | Out-Null }
    $grabL = [H]::RegisterHotKey([IntPtr]::Zero, 902, 0x0003, 0x4C)
    if ($grabL) { [H]::UnregisterHotKey([IntPtr]::Zero, 902) | Out-Null }
    Write-Host ('widget owns Ctrl+Alt+H: ' + (-not $grabH))
    Write-Host ('widget owns Ctrl+Alt+L: ' + (-not $grabL))

    # --- an outside click must dismiss the menu ---------------------------
    Open-Menu ($widget.Left + 60) ($widget.Top + 40)
    $menus = @(Get-MenuWindows $process.Id $widget.Handle)
    if ($menus.Count -eq 0) { throw 'context menu did not open' }
    $menu = $menus[0]
    Write-Host ('main menu: {0}x{1} at {2},{3}' -f $menu.Width, $menu.Height, $menu.Left, $menu.Top)

    Click-At 300 900
    Start-Sleep -Milliseconds 500
    $afterOutside = @(Get-MenuWindows $process.Id $widget.Handle)
    foreach ($w in $afterOutside) { Write-Host ('  leftover: {0} {1}x{2} at {3},{4}' -f $w.Class, $w.Width, $w.Height, $w.Left, $w.Top) }
    Write-Host ('menu windows left after outside click: ' + $afterOutside.Count)

    # --- Esc must dismiss the menu ---------------------------------------
    $widgetNow = Get-Windows $process.Id | Where-Object { $_.IsWidget } | Select-Object -First 1
    Open-Menu ($widgetNow.Left + 60) ($widgetNow.Top + 40)
    $menu3 = @(Get-MenuWindows $process.Id $widgetNow.Handle) | Select-Object -First 1
    if ($menu3) {
        [H]::PostMessage($menu3.Handle, 0x0100, [IntPtr]0x1B, [IntPtr]1) | Out-Null
        Start-Sleep -Milliseconds 120
        [H]::PostMessage($menu3.Handle, 0x0101, [IntPtr]0x1B, [IntPtr]1) | Out-Null
        Start-Sleep -Milliseconds 500
        $leftAfterEsc = @(Get-MenuWindows $process.Id $widgetNow.Handle)
        Write-Host ('menu windows left after Esc: ' + $leftAfterEsc.Count)
    } else {
        Write-Host 'menu did not open for the Esc check'
    }

    # --- hide, then bring it back with Ctrl+Alt+H --------------------------
    Start-Sleep -Milliseconds 600
    $visibleWidget = Get-Windows $process.Id | Where-Object { $_.IsWidget } | Select-Object -First 1
    if ($visibleWidget) {
        Open-Menu ($visibleWidget.Left + 60) ($visibleWidget.Top + 40)
        $menu2 = @(Get-MenuWindows $process.Id $visibleWidget.Handle) | Select-Object -First 1
        if ($menu2) {
            Click-At ($menu2.Left + 100) ($menu2.Top + 17)
        }
    }
    Start-Sleep -Milliseconds 600
    $hidden = @(Get-Windows $process.Id | Where-Object { $_.IsWidget }).Count -eq 0
    Write-Host ('hidden after clicking the hide item: ' + $hidden)

    $hotParam = [IntPtr]0x4E54
    [H]::PostMessage($widget.Handle, 0x0312, $hotParam, [IntPtr]::Zero) | Out-Null
    Start-Sleep -Milliseconds 800
    $shown = @(Get-Windows $process.Id | Where-Object { $_.IsWidget }).Count -gt 0
    Write-Host ('visible again after Ctrl+Alt+H: ' + $shown)

    if ($shown) {
        $again = Get-Windows $process.Id | Where-Object { $_.IsWidget } | Select-Object -First 1
        Write-Host ('widget after restore: {0}x{1} at {2},{3}' -f $again.Width, $again.Height, $again.Left, $again.Top)
        $after = Save-Shot $again.Left $again.Top $again.Width $again.Height (Join-Path $verify 'after-restore.png')
        Write-Host ('brightness after restore: ' + $after + ' (before: ' + $before + ')')
    }
}
finally {
    [H]::SetCursorPos($original.X, $original.Y) | Out-Null
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
}
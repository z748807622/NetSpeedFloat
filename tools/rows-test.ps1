[CmdletBinding()]
param(
    [string]$OutDir = 'docs'
)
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
public static class RT {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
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
$outDir = Join-Path $root $OutDir
$verifyDir = Join-Path $root 'docs\verify'
New-Item -ItemType Directory -Force -Path $outDir, $verifyDir | Out-Null

$original = New-Object RT+POINT
[RT]::GetCursorPos([ref]$original) | Out-Null

$backup = $null
if (Test-Path -LiteralPath $ini) {
    $backup = Get-Content -LiteralPath $ini -Raw -Encoding UTF8
}

$adapters = @([System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object {
        $_.OperationalStatus -eq 'Up' -and
        $_.NetworkInterfaceType -ne [System.Net.NetworkInformation.NetworkInterfaceType]::Loopback -and
        $_.NetworkInterfaceType -ne [System.Net.NetworkInformation.NetworkInterfaceType]::Tunnel
    })
Write-Host ('usable adapters: ' + $adapters.Count)
if ($adapters.Count -lt 2) {
    throw 'need at least two connected adapters for this probe'
}

function Get-Windows([int]$processId) {
    $script:tpid = $processId
    $script:found = @()
    $callback = [RT+EnumProc]{
        param($hWnd, $lParam)
        $owner = 0
        [RT]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
        if ($owner -eq $script:tpid -and [RT]::IsWindowVisible($hWnd)) {
            $class = New-Object System.Text.StringBuilder 200
            [RT]::GetClassName($hWnd, $class, 200) | Out-Null
            $rect = New-Object RT+RECT
            [RT]::GetWindowRect($hWnd, [ref]$rect) | Out-Null
            $exStyle = [RT]::GetWindowLong($hWnd, -20)
            $layered = (($exStyle -band 0x00080000) -ne 0)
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
    [RT]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:found
}

function Start-Widget([string]$text) {
    Set-Content -LiteralPath $ini -Value $text -Encoding UTF8 -NoNewline
    $script:process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2400
    [System.Windows.Forms.Application]::DoEvents()
    $windows = @(Get-Windows $script:process.Id)
    $widget = $windows | Where-Object { $_.IsWidget } | Select-Object -First 1
    if (-not $widget) { throw 'widget window not found' }
    return $widget
}

function Save-WindowShot($left, $top, $width, $height, $path, [int]$pad = 18) {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $cropLeft = [Math]::Max(0, $left - $pad)
    $cropTop = [Math]::Max(0, $top - $pad)
    $cropRight = [Math]::Min($screen.Width, $left + $width + $pad)
    $cropBottom = [Math]::Min($screen.Height, $top + $height + $pad)
    $bitmap = New-Object System.Drawing.Bitmap ($cropRight - $cropLeft), ($cropBottom - $cropTop)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($cropLeft, $cropTop, 0, 0, $bitmap.Size)
    $graphics.Dispose()
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host ('saved ' + $path)
}

function Click-At([int]$x, [int]$y) {
    [RT]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 200
    [RT]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 90
    [RT]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    $working = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $a = $adapters[0]
    $b = $adapters[1]
    $safeNameA = '行A'
    $safeNameB = '行B'

    # ---------------------------------------------------------------- three rows
    $config = @(
        '# rows probe',
        ('left=' + ($working.Right - 340)),
        ('top=' + ($working.Bottom - 285)),
        'topmost=1',
        'locked=0',
        'width=300',
        'height=212',
        'bgopacity=94',
        'textopacity=100',
        'overallgraph=1',
        '[row0]',
        'label=全部',
        'all=1',
        'graph=1',
        'adapters=',
        '[row1]',
        ('label=' + $safeNameA),
        'all=0',
        'graph=1',
        ('adapters=' + $a.Id),
        '[row2]',
        ('label=' + $safeNameB),
        'all=0',
        'graph=0',
        ('adapters=' + $b.Id)
    ) -join "`r`n"
    $widget = Start-Widget $config
    Write-Host ('three-row widget: {0}x{1} at {2},{3}' -f $widget.Width, $widget.Height, $widget.Left, $widget.Top)
    Write-Host ('expected 300x212 : ' + (($widget.Width -eq 300) -and ($widget.Height -eq 212)))
    Start-Sleep -Seconds 20
    [System.Windows.Forms.Application]::DoEvents()
    Save-WindowShot $widget.Left $widget.Top $widget.Width $widget.Height (Join-Path $outDir 'rows.png')

    # ---------------------------------------------------------------- row dialog
    [RT]::SetCursorPos(($widget.Left + 80), ($widget.Top + 30)) | Out-Null
    Start-Sleep -Milliseconds 200
    [RT]::PostMessage($widget.Handle, 0x0204, [IntPtr]2, [IntPtr]0) | Out-Null
    Start-Sleep -Milliseconds 120
    [RT]::PostMessage($widget.Handle, 0x0205, [IntPtr]0, [IntPtr]0) | Out-Null
    Start-Sleep -Milliseconds 900
    [System.Windows.Forms.Application]::DoEvents()

    $menu = Get-Windows $process.Id | Where-Object { -not $_.Layered -and $_.Class -like '*Window.*.app*' -and $_.Width -gt 120 -and $_.Width -lt 400 } |
        Sort-Object Width -Descending | Select-Object -First 1
    if (-not $menu) { throw 'context menu did not open' }
    Write-Host ('menu: {0}x{1} at {2},{3}' -f $menu.Width, $menu.Height, $menu.Left, $menu.Top)

    Click-At ($menu.Left + 100) ($menu.Top + 38)
    Start-Sleep -Milliseconds 900
    [System.Windows.Forms.Application]::DoEvents()

    $dialog = Get-Windows $process.Id | Where-Object { -not $_.Layered -and $_.Class -like '*Window.8.app*' -and $_.Width -gt 400 } |
        Select-Object -First 1
    if (-not $dialog) { throw 'row settings dialog did not open' }
    Write-Host ('dialog: {0}x{1} at {2},{3}' -f $dialog.Width, $dialog.Height, $dialog.Left, $dialog.Top)
    Save-WindowShot $dialog.Left $dialog.Top $dialog.Width $dialog.Height (Join-Path $outDir 'rows-dialog.png') 12

    $origin = New-Object RT+POINT
    [RT]::ClientToScreen($dialog.Handle, [ref]$origin) | Out-Null

    # select the second row, move it up, then switch its graph off
    Click-At ($origin.X + 100) ($origin.Y + 80)
    Start-Sleep -Milliseconds 300
    Click-At ($origin.X + 231) ($origin.Y + 292)
    Start-Sleep -Milliseconds 400
    Click-At ($origin.X + 400) ($origin.Y + 249)
    Start-Sleep -Milliseconds 400

    $okX = $origin.X + 534
    $okY = $origin.Y + 366
    Write-Host ('clicking OK at {0},{1}' -f $okX, $okY)
    Click-At $okX $okY
    Start-Sleep -Milliseconds 900
    [System.Windows.Forms.Application]::DoEvents()

    $after = Get-Content -LiteralPath $ini -Encoding UTF8
    $rowSections = @($after | Where-Object { $_ -match '^\[row\d+\]$' })
    $labels = @($after | Where-Object { $_ -like 'label=*' })
    $graphs = @($after | Where-Object { $_ -like 'graph=*' })
    Write-Host ('row sections after OK: ' + $rowSections.Count)
    Write-Host ('labels after OK: ' + ($labels -join ' | '))
    Write-Host ('graphs after OK: ' + ($graphs -join ' | '))
    Write-Host ('overallgraph kept: ' + [bool](@($after | Where-Object { $_ -eq 'overallgraph=1' }).Count))

    $stillOpen = @(Get-Windows $process.Id | Where-Object { -not $_.Layered -and $_.Class -like '*Window.8.app*' -and $_.Width -gt 400 })
    Write-Host ('dialog closed: ' + ($stillOpen.Count -eq 0))

    $post = @(Get-Windows $process.Id) | Where-Object { $_.IsWidget } | Select-Object -First 1
    if ($post) {
        Write-Host ('widget after OK: {0}x{1}' -f $post.Width, $post.Height)
    }

    # -------------------------------------------------- adapter checklist (row 0)
    if ($post) {
        [RT]::SetCursorPos(($post.Left + 60), ($post.Top + 40)) | Out-Null
        Start-Sleep -Milliseconds 200
        [RT]::PostMessage($post.Handle, 0x0204, [IntPtr]2, [IntPtr]0) | Out-Null
        Start-Sleep -Milliseconds 120
        [RT]::PostMessage($post.Handle, 0x0205, [IntPtr]0, [IntPtr]0) | Out-Null
        Start-Sleep -Milliseconds 900
        $menu2b = Get-Windows $process.Id | Where-Object {
            -not $_.Layered -and $_.Class -like '*Window.*.app*' -and $_.Width -gt 120 -and $_.Width -lt 400
        } | Select-Object -First 1
        if (-not $menu2b) { throw 'second menu did not open' }
        Click-At ($menu2b.Left + 100) ($menu2b.Top + 38)
        Start-Sleep -Milliseconds 900
        $dialog2 = Get-Windows $process.Id | Where-Object {
            -not $_.Layered -and $_.Class -like '*Window.8.app*' -and $_.Width -gt 400
        } | Select-Object -First 1
        if (-not $dialog2) { throw 'second row dialog did not open' }

        $origin2 = New-Object RT+POINT
        [RT]::ClientToScreen($dialog2.Handle, [ref]$origin2) | Out-Null
        Click-At ($origin2.X + 360) ($origin2.Y + 95)
        Start-Sleep -Milliseconds 350
        Click-At ($origin2.X + 534) ($origin2.Y + 366)
        Start-Sleep -Milliseconds 900

        $rows2 = Get-Content -LiteralPath $ini -Encoding UTF8
        $block = @()
        $inside = $false
        foreach ($line in $rows2) {
            if ($line -eq '[row0]') { $inside = $true; continue }
            if ($inside -and $line -like '`[*') { break }
            if ($inside) { $block += $line }
        }
        Write-Host ('row0 after unchecking an adapter: ' + ($block -join ' | '))
    }

    $process.Kill()
    Start-Sleep -Milliseconds 500
    [System.Windows.Forms.Application]::DoEvents()

    # ---------------------------------------------------------------- header off
    $config2 = @(
        '# rows probe without the overall block',
        ('left=' + ($working.Right - 340)),
        ('top=' + ($working.Bottom - 285)),
        'topmost=1',
        'locked=0',
        'width=300',
        'height=128',
        'bgopacity=94',
        'textopacity=100',
        'overallgraph=0',
        '[row0]',
        'label=全部',
        'all=1',
        'graph=0',
        'adapters=',
        '[row1]',
        ('label=' + $safeNameA),
        'all=0',
        'graph=0',
        ('adapters=' + $a.Id)
    ) -join "`r`n"
    $widget2 = Start-Widget $config2
    Write-Host ('no-header widget: {0}x{1}' -f $widget2.Width, $widget2.Height)
    Write-Host ('expected 300x128 : ' + (($widget2.Width -eq 300) -and ($widget2.Height -eq 128)))
    Save-WindowShot $widget2.Left $widget2.Top $widget2.Width $widget2.Height (Join-Path $verifyDir 'no-header.png')

    $process.Kill()
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.Application]::DoEvents()
}
finally {
    [RT]::SetCursorPos($original.X, $original.Y) | Out-Null
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    if ($null -ne $backup) {
        [System.IO.File]::WriteAllText($ini, $backup, (New-Object System.Text.UTF8Encoding($false)))
    }
}
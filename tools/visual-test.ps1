[CmdletBinding()]
param(
    [string]$OutDir = 'docs\verify',
    # stripes | white | black
    [string]$BackdropKind = 'stripes'
)

$ErrorActionPreference = 'Stop'
trap {
    Write-Host ('TRAP: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    exit 1
}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'
$docDir = Join-Path $root $OutDir
New-Item -ItemType Directory -Force -Path $docDir | Out-Null

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class W32
{
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

$backup = $null
if (Test-Path -LiteralPath $ini) {
    $backup = Get-Content -LiteralPath $ini -Raw -Encoding UTF8
}

Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

# ---------------------------------------------------------------- backdrop

# Picks the wallpaper behind the widget. 'white'/'black' remove the striped paint handler so the
# backdrop is a flat colour; anything else keeps the magenta/yellow stripes.
function Set-Backdrop {
    param([string]$Kind)
    switch ($Kind) {
        'white' { $script:backdropColor = [System.Drawing.Color]::White }
        'black' { $script:backdropColor = [System.Drawing.Color]::Black }
        default { $script:backdropColor = $null }
    }
    if ($null -ne $script:backdropColor) {
        $script:backdrop.BackColor = $script:backdropColor
        if ($script:stripeAttached) {
            $script:backdrop.Remove_Paint([System.Windows.Forms.PaintEventHandler]$script:stripeHandler)
            $script:stripeAttached = $false
        }
    } else {
        $script:backdrop.BackColor = [System.Drawing.Color]::FromArgb(255, 0, 200)
        if (-not $script:stripeAttached) {
            $script:backdrop.Add_Paint($script:stripeHandler)
            $script:stripeAttached = $true
        }
    }
    $script:backdrop.Invalidate()
    $script:backdrop.Update()
    [System.Windows.Forms.Application]::DoEvents()
    Start-Sleep -Milliseconds 250
    [System.Windows.Forms.Application]::DoEvents()
}

$backdrop = New-Object System.Windows.Forms.Form
$backdrop.FormBorderStyle = 'None'
$backdrop.StartPosition = 'Manual'
$backdrop.Bounds = New-Object System.Drawing.Rectangle -ArgumentList 120, 140, 1000, 520
$backdrop.ShowInTaskbar = $false
$backdrop.BackColor = [System.Drawing.Color]::FromArgb(255, 0, 200)
$script:stripeHandler = {
    param($sender, $eventArgs)
    $g = $eventArgs.Graphics
    $band = 26
    for ($x = 0; $x -lt $sender.Width; $x += $band) {
        if ((($x / $band) % 2) -eq 0) {
            $colour = [System.Drawing.Color]::FromArgb(255, 0, 200)
        } else {
            $colour = [System.Drawing.Color]::FromArgb(255, 230, 0)
        }
        $brush = New-Object System.Drawing.SolidBrush $colour
        $g.FillRectangle($brush, $x, 0, $band, $sender.Height)
        $brush.Dispose()
    }
}
$script:stripeAttached = $false
$script:backdropColor = $null
$backdrop.Add_Paint($script:stripeHandler)
$script:stripeAttached = $true
$backdrop.TopMost = $false
$backdrop.Show()
[System.Windows.Forms.Application]::DoEvents()
Start-Sleep -Milliseconds 500
Set-Backdrop $BackdropKind

function Find-WidgetWindow([int]$processId) {
    $callback = [W32+EnumProc]{
        param($hWnd, $lParam)
        $ownerPid = 0
        [W32]::GetWindowThreadProcessId($hWnd, [ref]$ownerPid) | Out-Null
        if ($ownerPid -eq $processId -and [W32]::IsWindowVisible($hWnd)) {
            $script:foundHandle = $hWnd
        }
        return $true
    }
    $script:foundHandle = [IntPtr]::Zero
    [W32]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
    return $script:foundHandle
}

function Max-Luminance($bitmap, $rect) {
    $max = 0
    for ($y = $rect.Top; $y -lt $rect.Bottom; $y++) {
        for ($x = $rect.Left; $x -lt $rect.Right; $x++) {
            $c = $bitmap.GetPixel($x, $y)
            $lum = [int](($c.R * 0.3) + ($c.G * 0.6) + ($c.B * 0.1))
            if ($lum -gt $max) { $max = $lum }
        }
    }
    return $max
}

$results = @()

function Invoke-Case {
    param(
        [string]$Name,
        [int]$Width = 244,
        [int]$Height = 88,
        [int]$Background = 94,
        [int]$Text = 100,
        [int]$Locked = 0,
        [string]$Label = '',
        [string]$Backdrop = 'preset'
    )

    Set-Backdrop $Backdrop

    $lines = @(
        '# generated by visual-test.ps1'
        'left=460'
        'top=300'
        'topmost=1'
        ('locked=' + $Locked)
        ('width=' + $Width)
        ('height=' + $Height)
        ('bgopacity=' + $Background)
        ('textopacity=' + $Text)
    )
    Set-Content -LiteralPath $ini -Value $lines -Encoding ASCII

    $process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 2400
    [System.Windows.Forms.Application]::DoEvents()

    $handle = Find-WidgetWindow $process.Id
    if ($handle -eq [IntPtr]::Zero) {
        throw ('widget window not found for case ' + $Name)
    }

    $rect = New-Object W32+RECT
    [W32]::GetWindowRect($handle, [ref]$rect) | Out-Null
    $exStyle = [W32]::GetWindowLong($handle, -20)

    $originX = $rect.Left - 24
    $originY = $rect.Top - 24
    $captureWidth = ($rect.Right - $rect.Left) + 48
    $captureHeight = ($rect.Bottom - $rect.Top) + 48

    $bitmap = New-Object System.Drawing.Bitmap $captureWidth, $captureHeight
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($originX, $originY, 0, 0, $bitmap.Size)
    $graphics.Dispose()

    $path = Join-Path $docDir ($Name + '.png')
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)

    # The capture origin sits 24 px up and left of the window; the rounded corner is transparent
    # there, so the panel is probed ~20 px inside the top edge and the backdrop 8 px outside it.
    $panelPixel = $bitmap.GetPixel(24 + 20, 24 + 16)
    $backdropPixel = $bitmap.GetPixel(24 - 8, 24 - 8)
    $textLeft = 26 + 12
    $textTop = 26 + 12
    $textWidth = [Math]::Max(10, ($rect.Right - $rect.Left) - 24)
    $textHeight = [Math]::Max(10, ($rect.Bottom - $rect.Top) - 40)
    $textRect = New-Object System.Drawing.Rectangle -ArgumentList $textLeft, $textTop, $textWidth, $textHeight
    $maxText = Max-Luminance $bitmap $textRect

    $script:results += [pscustomobject]@{
        Name       = $Name
        Label      = $Label
        Window     = ('{0}x{1}' -f ($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top))
        PanelRGB   = ('{0},{1},{2}' -f $panelPixel.R, $panelPixel.G, $panelPixel.B)
        BackdropRGB = ('{0},{1},{2}' -f $backdropPixel.R, $backdropPixel.G, $backdropPixel.B)
        MaxTextLum = $maxText
        ClickThrough = [bool]($exStyle -band 0x20)
        Handle     = $handle
        ProcessId  = $process.Id
    }

    if ($Locked -eq 1) {
        # Simulate Ctrl+Alt+L: the widget handles WM_HOTKEY itself.
        [W32]::PostMessage($handle, 0x0312, [IntPtr]0x4E53, [IntPtr]::Zero) | Out-Null
        Start-Sleep -Milliseconds 600
        [System.Windows.Forms.Application]::DoEvents()
        $after = [W32]::GetWindowLong($handle, -20)
        $script:results += [pscustomobject]@{
            Name       = ($Name + '-after-hotkey')
            Label      = 'unlock via Ctrl+Alt+L'
            Window     = ''
            PanelRGB   = ''
            BackdropRGB = ''
            MaxTextLum = $null
            ClickThrough = [bool]($after -band 0x20)
            Handle     = $handle
            ProcessId  = $process.Id
        }
    }

    $bitmap.Dispose()
    $process.Kill()
    Start-Sleep -Milliseconds 500
    [System.Windows.Forms.Application]::DoEvents()
}

Invoke-Case -Name 'case-a-default'      -Label 'bg 94 / text 100 / 244x88'
Invoke-Case -Name 'case-b-clear-panel'  -Label 'bg 25 / text 100'  -Background 25
Invoke-Case -Name 'case-c-faint-text'   -Label 'bg 94 / text 35'   -Text 35
Invoke-Case -Name 'case-d-big'          -Label 'bg 94 / text 100 / 366x132' -Width 366 -Height 132
Invoke-Case -Name 'case-e-text-only'    -Label 'bg 0 / text 100'   -Background 0
Invoke-Case -Name 'case-f-locked'       -Label 'locked, then unlock via hotkey' -Locked 1

# White wallpaper: the text set has to flip to dark, and the plate must not survive at bg 0.
Invoke-Case -Name 'case-k-on-white'         -Label 'white backdrop / bg 94'           -Backdrop white
Invoke-Case -Name 'case-l-on-white-clear'   -Label 'white backdrop / bg 0 (no plate)'  -Backdrop white -Background 0
Invoke-Case -Name 'case-m-on-white-tint'    -Label 'white backdrop / bg 25'           -Backdrop white -Background 25

# Black wallpaper: the original white set, and the plate still fades out.
Invoke-Case -Name 'case-n-on-black'         -Label 'black backdrop / bg 94'           -Backdrop black
Invoke-Case -Name 'case-o-on-black-clear'   -Label 'black backdrop / bg 0 (no plate)'  -Backdrop black -Background 0

$backdrop.Close()
[System.Windows.Forms.Application]::DoEvents()

if ($null -ne $backup) {
    [System.IO.File]::WriteAllText($ini, $backup, (New-Object System.Text.UTF8Encoding($false)))
}

$results | Format-Table -AutoSize | Out-String -Width 200

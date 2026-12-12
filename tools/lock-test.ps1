[CmdletBinding()]
param(
    [int]$Width = 244,
    [int]$Height = 88,
    [int]$Locked = 1,
    [int]$Background = 94,
    [int]$Text = 100
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Q {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint m, uint k);
  [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
'@

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\NetSpeedFloat.exe'
$ini = Join-Path $root 'dist\NetSpeedFloat.ini'

$process = $null
try {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    Set-Content -LiteralPath $ini -Encoding ASCII -Value @(
        'left=460', 'top=300', 'topmost=1', ('locked=' + $Locked),
        ('width=' + $Width), ('height=' + $Height),
        ('bgopacity=' + $Background), ('textopacity=' + $Text)
    )

    $process = [System.Diagnostics.Process]::Start($exe)
    Start-Sleep -Milliseconds 1800

    function Get-State {
        param([int]$processId)
        $script:found = [IntPtr]::Zero
        $callback = [Q+EnumProc]{
            param($hWnd, $lParam)
            $owner = 0
            [Q]::GetWindowThreadProcessId($hWnd, [ref]$owner) | Out-Null
            if ($owner -eq $script:tpid -and [Q]::IsWindowVisible($hWnd)) {
                $script:found = $hWnd
            }
            return $true
        }
        $script:tpid = $processId
        [Q]::EnumWindows($callback, [IntPtr]::Zero) | Out-Null
        $handle = $script:found
        $ex = [Q]::GetWindowLong($handle, -20)
        $rect = New-Object Q+RECT
        [Q]::GetWindowRect($handle, [ref]$rect) | Out-Null
        return [pscustomobject]@{
            Handle      = $handle
            ExStyle     = ('0x{0:X8}' -f $ex)
            Transparent = [bool]($ex -band 0x20)
            Layered     = [bool]($ex -band 0x80000)
            Window      = ('{0}x{1} at {2},{3}' -f ($rect.R - $rect.L), ($rect.B - $rect.T), $rect.L, $rect.T)
        }
    }

    $before = Get-State $process.Id
    Write-Host '--- startup ---'
    $before | Format-List | Out-String

    $stolen = [Q]::RegisterHotKey([IntPtr]::Zero, 777, 0x0003, 0x4C)
    if ($stolen) { [Q]::UnregisterHotKey([IntPtr]::Zero, 777) | Out-Null }
    Write-Host ('another process could take Ctrl+Alt+L: ' + $stolen)
    Write-Host ('=> widget owns the hotkey: ' + (-not $stolen))

    Write-Host '--- after posting WM_HOTKEY (simulated Ctrl+Alt+L) ---'
    [Q]::PostMessage($before.Handle, 0x0312, [IntPtr]0x4E53, [IntPtr]::Zero) | Out-Null
    Start-Sleep -Milliseconds 900
    (Get-State $process.Id) | Format-List | Out-String

    Write-Host '--- ini after unlock ---'
    Get-Content -LiteralPath $ini -Raw
}
finally {
    Get-Process NetSpeedFloat -ErrorAction SilentlyContinue | Stop-Process -Force
}
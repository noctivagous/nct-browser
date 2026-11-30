# Launches NCT Browser and Chrome for Testing tiled side by side with
# EQUAL, NON-OVERLAPPING visible bounds and an equalized layout viewport.
#
# Placement uses the official windowing calls properly:
#   - SystemParametersInfo(SPI_GETWORKAREA) for the usable screen area
#   - DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS) for each
#     window's VISIBLE rect (the outer rect includes invisible resize
#     borders + shadow, which is why naive SetWindowPos tiling overlaps)
#   - SetWindowPos corrected by the invisible margins
# The NCT window is then width-adjusted in a small loop until the app's
# own reported layout viewport (debug server /state) equals the target,
# so the comparison in compare.py runs both engines at the same width
# by construction, not by assumption.
#
# Usage: powershell -File launch-side-by-side.ps1 [url] [viewportWidth]
param(
    [string]$Url = "https://example.com/",
    [int]$ViewportWidth = 0   # 0 = auto: fits both windows as equal halves
)
$ErrorActionPreference = 'Stop'

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Win32 {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, out RECT rect, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT rect, int size);
}
"@

function Get-VisibleRect([IntPtr]$h) {
    $ext = New-Object Win32+RECT
    [void][Win32]::DwmGetWindowAttribute($h, 9, [ref]$ext, [Runtime.InteropServices.Marshal]::SizeOf($ext))
    return $ext
}

function Set-VisibleRect([IntPtr]$h, [int]$x, [int]$y, [int]$w, [int]$hgt) {
    $win = New-Object Win32+RECT
    [void][Win32]::GetWindowRect($h, [ref]$win)
    $ext = Get-VisibleRect $h
    $ml = $ext.Left - $win.Left; $mt = $ext.Top - $win.Top
    $mr = $win.Right - $ext.Right; $mb = $win.Bottom - $ext.Bottom
    [void][Win32]::SetWindowPos($h, [IntPtr]::Zero, $x - $ml, $y - $mt, $w + $ml + $mr, $hgt + $mt + $mb, 0x0010) # SWP_NOACTIVATE
}

function Get-NctViewport {
    try {
        $state = (Invoke-WebRequest -UseBasicParsing http://127.0.0.1:8797/state -TimeoutSec 5).Content
        if ($state -match 'last viewport: (\d+) x (\d+)') { return [int]$Matches[1] }
        if ($state -match 'paint surface \(device px\): \((\d+), (\d+)\)') { return [int]$Matches[1] }
    } catch { }
    return $null
}

# --- work area split in two ---
$work = New-Object Win32+RECT
[void][Win32]::SystemParametersInfo(0x0030, 0, [ref]$work, 0) # SPI_GETWORKAREA
$midX = $work.Left + [int](($work.Right - $work.Left) / 2)
$height = $work.Bottom - $work.Top
if ($ViewportWidth -le 0) {
    # The largest viewport that fits BOTH windows as equal halves:
    # half the work area minus ~20px of frame + scrollbar per window.
    $ViewportWidth = [int]((($work.Right - $work.Left) / 2 - 20) / 10) * 10
}

# --- NCT Browser (left half) ---
$appExe = 'C:\dev\nct-browser\src\Nct.Browser.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe'
$nct = Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $nct) { $nct = Start-Process $appExe -PassThru }
for ($i = 0; $i -lt 40 -and $nct.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $nct.Refresh() }
Set-VisibleRect $nct.MainWindowHandle $work.Left $work.Top ($midX - $work.Left) $height

# Equalize the layout viewport: resize by the measured delta until the
# app's own reported viewport equals the target (max 4 passes).
for ($pass = 0; $pass -lt 4; $pass++) {
    Start-Sleep -Milliseconds 900
    $vw = Get-NctViewport
    if ($null -eq $vw) { continue }
    $delta = $ViewportWidth - $vw
    if ([Math]::Abs($delta) -le 1) { break }
    $ext = Get-VisibleRect $nct.MainWindowHandle
    Set-VisibleRect $nct.MainWindowHandle $ext.Left $ext.Top (($ext.Right - $ext.Left) + $delta) ($ext.Bottom - $ext.Top)
}
$nctVw = Get-NctViewport

# --- Chrome for Testing (right half) ---
$chromeExe = 'C:\dev\chrome-for-testing\158.0.8127.88\chrome-win64\chrome.exe'
$chrome = Get-Process chrome -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $chromeExe -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $chrome) {
    $chrome = Start-Process $chromeExe -ArgumentList @(
        '--remote-debugging-port=9223', '--user-data-dir=C:\dev\cft-profile',
        '--no-first-run', '--no-default-browser-check', '--hide-scrollbars', $Url) -PassThru
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 500
        $chrome = Get-Process chrome -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq $chromeExe -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
        if ($chrome) { break }
    }
}
# Chrome starts exactly at NCT's final right edge (the equalization
# loop may have moved it a few px off the midpoint): no overlap, ever.
$nctFinal = Get-VisibleRect $nct.MainWindowHandle
Set-VisibleRect $chrome.MainWindowHandle $nctFinal.Right $work.Top ($work.Right - $nctFinal.Right) $height

# --- report measured geometry ---
$nctExt = Get-VisibleRect $nct.MainWindowHandle
$chrExt = Get-VisibleRect $chrome.MainWindowHandle
"work area:        $($work.Left),$($work.Top) $($work.Right - $work.Left)x$($work.Bottom - $work.Top)"
"nct visible rect: $($nctExt.Left),$($nctExt.Top) $($nctExt.Right - $nctExt.Left)x$($nctExt.Bottom - $nctExt.Top)"
"chrome vis. rect: $($chrExt.Left),$($chrExt.Top) $($chrExt.Right - $chrExt.Left)x$($chrExt.Bottom - $chrExt.Top)"
"overlap:          $($nctExt.Right -gt $chrExt.Left)"
"nct viewport:     $nctVw (target $ViewportWidth) - compare.py pins Chrome to this width via CDP emulation and verifies both"
"nct debug:        http://127.0.0.1:8797/state"
"cdp:              http://127.0.0.1:9223/json/list"
"compare:          python tools\compare\compare.py $Url"

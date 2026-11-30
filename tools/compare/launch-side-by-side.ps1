# Opens NCT Browser and Chrome for Testing side by side on the same page,
# both queryable: NCT through its debug server (127.0.0.1:8797), Chrome for
# Testing through CDP (127.0.0.1:9223). Run compare.py afterwards.
param(
    [string]$Url = "https://example.com/",
    [string]$CftVersion = "158.0.8127.88"
)
$ErrorActionPreference = 'Stop'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class WinPos {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
"@

$nctExe = 'C:\dev\nct-browser\src\Nct.Browser.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe'
$nct = Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $nct) { $nct = Start-Process $nctExe -PassThru; Start-Sleep -Seconds 3; $nct.Refresh() }
if ($nct.MainWindowHandle -ne 0) { [WinPos]::SetWindowPos($nct.MainWindowHandle, [IntPtr]::Zero, 20, 40, 1100, 840, 0x0040) | Out-Null }

$chromeExe = "C:\dev\chrome-for-testing\$CftVersion\chrome-win64\chrome.exe"
$chrome = Get-Process chrome -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $chromeExe } | Select-Object -First 1
if (-not $chrome) {
    Start-Process $chromeExe -ArgumentList @(
        '--remote-debugging-port=9223',
        '--user-data-dir=C:\dev\cft-profile',
        '--no-first-run', '--no-default-browser-check',
        '--window-position=1140,40', '--window-size=760,840',
        $Url)
    Start-Sleep -Seconds 3
}
"nct debug:  http://127.0.0.1:8797/state"
"cdp:        http://127.0.0.1:9223/json/list"
"compare:    python tools\compare\compare.py $Url"

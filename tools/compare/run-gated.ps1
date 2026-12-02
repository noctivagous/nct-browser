# Runs the gated-image probe against the running app.
# Usage: run-gated.ps1 [blocked|early]
param([string]$Mode = "early")
$ErrorActionPreference = 'Stop'
$debugLogPath = Join-Path $env:LOCALAPPDATA 'NctBrowser\debug.log'
$tokenMatches = [regex]::Matches((Get-Content $debugLogPath -Raw), 'debug token \(this launch\): ([0-9a-f]{64})')
$env:NCT_DEBUG_TOKEN = $tokenMatches[$tokenMatches.Count - 1].Groups[1].Value
$python = 'C:\Users\jprat\AppData\Local\Programs\Python\Python310\python.exe'
Get-CimInstance Win32_Process -Filter "Name='python.exe'" | Where-Object { $_.CommandLine -like '*gated-server*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
for ($i = 0; $i -lt 20; $i++) {
    if (-not (Get-NetTCPConnection -LocalPort 8794 -State Listen -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 250
}
Remove-Item 'C:\dev\flight-evidence\gated-server.log' -ErrorAction SilentlyContinue
$server = Start-Process $python -ArgumentList 'C:\dev\nct-browser\tools\compare\gated-server.py', 'C:\dev\nct-browser\tools\compare\testpages', '8794', 'C:\dev\flight-evidence\gated-server.log' -PassThru -WindowStyle Hidden
for ($i = 0; $i -lt 20; $i++) {
    Start-Sleep -Milliseconds 250
    try { if ((Invoke-WebRequest -UseBasicParsing 'http://127.0.0.1:8794/reset' -TimeoutSec 2).StatusCode -eq 200) { break } } catch { }
}
try {
    & $python C:\dev\nct-browser\tools\compare\gated-probe.py $Mode
    exit $LASTEXITCODE
} finally {
    Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
}

# WPT linediff sweep, manifest-driven: the page list is
# testpages\wpt\pages.txt. Adding a WPT page = drop the verbatim test
# file into testpages\wpt and add one line to pages.txt.
# Relaunches the side-by-side pair and the app, then linediffs every
# manifest page plus example.com.
$py = "C:\Users\jprat\AppData\Local\Programs\Python\Python310\python.exe"
$env:NCT_BROWSER_DEBUG_SERVER = '1'
$cmp = $PSScriptRoot
Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Get-Process chrome -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*chrome-for-testing*" } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1
& powershell -NoProfile -File "$cmp\launch-side-by-side.ps1" | Out-Null
Start-Process "C:\dev\nct-browser\src\Nct.Browser.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe"
Start-Sleep -Seconds 7
$debugLogPath = Join-Path $env:LOCALAPPDATA 'NctBrowser\debug.log'
$tokenMatches = [regex]::Matches((Get-Content $debugLogPath -Raw), 'debug token \(this launch\): ([0-9a-f]{64})')
$env:NCT_DEBUG_TOKEN = $tokenMatches[$tokenMatches.Count - 1].Groups[1].Value
$pages = Get-Content "$cmp\testpages\wpt\pages.txt" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne "" -and -not $_.StartsWith("#") }
foreach ($page in $pages) {
    $url = "http://127.0.0.1:8793/$page"
    Write-Host "===== $page"
    & $py "$cmp\linediff.py" $url 2>&1 | Select-Object -Last 4
    Write-Host "exit=$LASTEXITCODE"
}
Write-Host "===== https://example.com/"
& $py "$cmp\linediff.py" "https://example.com/" 2>&1 | Select-Object -Last 3
Write-Host "exit=$LASTEXITCODE"

# Runs the conformance suite manifest (suite.txt) against the live app.
# Prerequisites: the NCT app running with the debug token set (launch-app.ps1),
# the DSF-1 reference Chrome on 9224 (launch-chrome-ref.ps1) for compare rows,
# the side-by-side Chrome on 9223 (launch-side-by-side.ps1) for linediff rows,
# and the testpages server on 8793 (serve-testpages.ps1).
# Usage: powershell -File run-suite.ps1 [-Manifest suite.txt] [-Tag name]
param([string]$Manifest = "$PSScriptRoot\suite.txt", [string]$Tag = "suite")
$debugLogPath = Join-Path $env:LOCALAPPDATA 'NctBrowser\debug.log'
$tokenMatches = [regex]::Matches((Get-Content $debugLogPath -Raw), 'debug token \(this launch\): ([0-9a-f]{64})')
$env:NCT_DEBUG_TOKEN = $tokenMatches[$tokenMatches.Count - 1].Groups[1].Value
$py = "C:\Users\jprat\AppData\Local\Programs\Python\Python310\python.exe"
$results = @()
foreach ($row in Get-Content $Manifest) {
    $row = $row.Trim()
    if ($row -eq "" -or $row.StartsWith("#")) { continue }
    $parts = $row -split '\s+', 2
    $mode = $parts[0]; $page = $parts[1]
    $url = "http://127.0.0.1:8793/$page"
    Write-Host "===== $mode $page"
    if ($mode -eq "compare") {
        $env:NCT_CHROME_PORT = "9224"
        $safe = $page -replace '[\\/]', '_'
        & $py "$PSScriptRoot\compare.py" $url --json "C:\dev\flight-evidence\compare-$Tag-$safe.json" | Select-Object -Last 3
    } elseif ($mode -eq "linediff") {
        $env:NCT_CHROME_PORT = "9223"
        & $py "$PSScriptRoot\linediff.py" $url | Select-Object -Last 3
    } else {
        Write-Host "unknown mode '$mode' - skipped"
        continue
    }
    $code = $LASTEXITCODE
    Write-Host "exit=$code"
    $results += [pscustomobject]@{ Mode = $mode; Page = $page; Exit = $code }
}
Write-Host ""
Write-Host "===== suite summary ($Tag)"
$results | Format-Table -AutoSize | Out-String | Write-Host
$failed = @($results | Where-Object { $_.Exit -ne 0 })
Write-Host ("{0} passed, {1} failed of {2}" -f ($results.Count - $failed.Count), $failed.Count, $results.Count)
if ($failed.Count -gt 0) { exit 1 }

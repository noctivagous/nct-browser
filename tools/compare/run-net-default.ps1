# App-level regression for the page-network default (see
# docs/page-network-access.md). Two arms, each launching the app
# executable directly with a controlled environment:
#   normal : NCT_ALLOW_PAGE_NETWORK absent  -> an external script must
#            load and update the page (the intended product default).
#   denied : NCT_ALLOW_PAGE_NETWORK = '0'   -> the same script must be
#            blocked by the capability check (the explicit opt-out).
# The debug server stays opt-in: this harness sets its own token.
# Exit 0 only when both arms match the intended end state.
$ErrorActionPreference = 'Stop'
$env:NCT_BROWSER_DEBUG_SERVER = '1'
$exe = 'C:\dev\nct-browser\src\Nct.Browser.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe'
$python = 'C:\Users\jprat\AppData\Local\Programs\Python\Python310\python.exe'
$page = 'http://127.0.0.1:8793/net-script.html'
$failures = 0

function Run-Arm([string]$name, [string]$grant, [string]$expect) {
    if ($null -eq $grant) {
        [Environment]::SetEnvironmentVariable('NCT_ALLOW_PAGE_NETWORK', $null, 'Process')
    } else {
        $env:NCT_ALLOW_PAGE_NETWORK = $grant
    }
    Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 600
    Start-Process $exe
    Start-Sleep -Seconds 4
    $debugLogPath = Join-Path $env:LOCALAPPDATA 'NctBrowser\debug.log'
    $tokenMatches = [regex]::Matches((Get-Content $debugLogPath -Raw), 'debug token \(this launch\): ([0-9a-f]{64})')
    $env:NCT_DEBUG_TOKEN = $tokenMatches[$tokenMatches.Count - 1].Groups[1].Value
    & $python C:\dev\net-probe.py $page $expect
    if ($LASTEXITCODE -eq 0) { "$name arm: PASS" } else { "$name arm: FAIL"; $script:failures++ }
}

Run-Arm 'normal' $null 'injected'
Run-Arm 'denied' '0' 'blocked'
Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
if ($failures -gt 0) { "net-default regression: $failures arm(s) failing"; exit 1 }
"net-default regression: both arms pass"

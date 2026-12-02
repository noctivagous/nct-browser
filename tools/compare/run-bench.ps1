# Section 5 bench runner: for each configuration, relaunches the
# app with the configuration's environment and probes each
# fixture twice. Results land as JSON lines in
# C:\dev\flight-evidence\bench-results.jsonl.
#   run-bench.ps1
$ErrorActionPreference = 'Stop'
$python = 'C:\Users\jprat\AppData\Local\Programs\Python\Python310\python.exe'
$exe = 'C:\dev\nct-browser\src\Nct.Browser.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Nct.Browser.App.exe'
$out = 'C:\dev\flight-evidence\bench-results.jsonl'
Remove-Item $out -ErrorAction SilentlyContinue

Get-CimInstance Win32_Process -Filter "Name='python.exe'" | Where-Object { $_.CommandLine -like '*bench-server*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Process $python -ArgumentList 'C:\dev\nct-browser\tools\compare\bench-server.py', '8796' -WindowStyle Hidden
Start-Sleep -Seconds 1

$configs = @(
    @{ Name = 'legacy';    Sched = '0'; Prio = '' },
    @{ Name = 'scheduler'; Sched = '';  Prio = '' },
    @{ Name = 'priority';  Sched = '';  Prio = '1' }
)
$fixtures = @(
    @{ Name = 'heavy';    Url = 'http://127.0.0.1:8796/heavy?n=40&delay=30'; Expected = 40 },
    @{ Name = 'shell';    Url = 'http://127.0.0.1:8796/shell?n=12&delay=30'; Expected = 12 },
    @{ Name = 'longtext'; Url = 'http://127.0.0.1:8796/longtext'; Expected = 0 }
)
foreach ($cfg in $configs) {
    Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 700
    $env:NCT_BROWSER_DEBUG_SERVER = '1'
    $env:NCT_WORK_SCHEDULER = $cfg.Sched
    $env:NCT_WORK_SCHEDULER_PRIORITY = $cfg.Prio
    Start-Process $exe
    Start-Sleep -Seconds 8
    $env:NCT_DEBUG_TOKEN = & C:\dev\get-debug-token.ps1
    # Warm-up: the first navigation of a fresh process pays
    # one-time costs (JIT, connection pool); discard it so the
    # measured repetitions are comparable across configurations.
    & $python C:\dev\nct-browser\tools\compare\bench-probe.py 'http://127.0.0.1:8796/heavy?n=8&delay=10' warmup 8 | Out-Null
    foreach ($fx in $fixtures) {
        for ($rep = 1; $rep -le 2; $rep++) {
            $tag = "$($cfg.Name)-$($fx.Name)-$rep"
            & $python C:\dev\nct-browser\tools\compare\bench-probe.py $fx.Url $tag $fx.Expected | Add-Content $out
        }
    }
}
Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Get-Content $out

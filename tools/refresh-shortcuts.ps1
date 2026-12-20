<#
.SYNOPSIS
Build a verified Debug snapshot from this checkout without closing open
browsers, and record it as the current Debug build.

.DESCRIPTION
The verified snapshot's exe path and NCTBUILD line are written to
C:\dev\nct-browser-snapshots\current-debug.txt. The desktop
"NCT Browser (Debug)" icon is NOT pointed at the build: it runs
tools\launch-debug.ps1, which reads this pointer, rebuilds via this
script when the recorded build is stale, and launches the recorded
exe. This script never touches the desktop icon.

FENCE (2026-12-11): a snapshot may only be built from a clean checkout
of main. An investigation once colonised this checkout (local main
advanced to its commits, tree dirty in the rendering core) and its
builds silently became "the current Debug build". This script refuses
any other state and leaves the recorded build unchanged.
#>
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$engine = Join-Path $repo 'external\nct-layout-engine'
$project = Join-Path $repo 'src\Nct.Browser.App\Nct.Browser.App.csproj'
$buildRoot = 'C:\dev\nct-browser-snapshots'

function Get-Revision([string]$path) {
    $value = git -C $path rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read git revision in $path" }
    return $value.Trim()
}
function Get-Status([string]$path) {
    $lines = @(git -C $path status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw "Cannot read git status in $path" }
    return ($lines -join "`n")
}
function Get-BuildInfo([string]$path) {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $path 'Nct.Browser.App.dll'))
    foreach ($offset in 0, 1) {
        $length = $bytes.Length - $offset; if ($length % 2) { $length-- }
        $text = [Text.Encoding]::Unicode.GetString($bytes, $offset, $length)
        $match = [regex]::Match($text, 'NCTBUILD\|browser=([0-9a-f]{40}|unknown)\|engine=([0-9a-f]{40}|unknown)\|config=(\w+)\|built=([^|]+)\|dirty=(true|false)')
        if ($match.Success) { return $match }
    }
    throw "No build provenance found in $path"
}

# GUARD (2026-12-17): the app probes NCTJSCCreateRealmContext at startup
# (JavaScriptCoreEngine.realmConstructionAvailable) and cannot create a
# realm without it — every page load fails. The build copies
# JavaScriptCore.dll from the untracked drop folder
# src\Nct.Browser.Core\JavaScript\native\win-x64\, which has twice
# shipped a stock WebKit bundle lacking the export. Refuse to record a
# snapshot whose JavaScriptCore.dll lacks the export, and leave the
# previous snapshot current.
$JscRealmExport = 'NCTJSCCreateRealmContext'
function Test-JscRealmExport([string]$dllPath, [string]$expectedExport = 'NCTJSCCreateRealmContext') {
    if ([string]::IsNullOrEmpty($expectedExport)) { throw 'JavaScriptCore export guard misconfigured: expected export name is empty.' }
    if (-not (Test-Path -LiteralPath $dllPath)) {
        throw "JavaScriptCore export guard failed: missing DLL '$dllPath'; expected it to carry the '$expectedExport' export. The recorded current build was not changed."
    }
    $size = (Get-Item -LiteralPath $dllPath).Length
    $bytes = [IO.File]::ReadAllBytes($dllPath)
    $text = [Text.Encoding]::ASCII.GetString($bytes)
    if (-not $text.Contains($expectedExport)) {
        throw "JavaScriptCore export guard failed: '$dllPath' ($size bytes) has no '$expectedExport' export (stock or stale bundle?). The recorded current build was not changed."
    }
    return $size
}

$browserCommit = Get-Revision $repo
$engineCommit = Get-Revision $engine
$browserStatus = Get-Status $repo
$engineStatus = Get-Status $engine
$dirty = if ($browserStatus) { 'true' } else { 'false' }
$branch = git -C $repo symbolic-ref --short -q HEAD
if ($LASTEXITCODE -ne 0) { $branch = '' }
if ($branch -ne 'main' -or $browserStatus -or $engineStatus) {
    throw "Refusing to build a snapshot from a checkout that is not clean main (branch='$branch', browser dirty=$([bool]$browserStatus), engine dirty=$([bool]$engineStatus)). The recorded current build was not changed."
}
$snapshot = Join-Path $buildRoot ([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$debug = Join-Path $snapshot 'Debug'
New-Item -ItemType Directory -Path $debug -Force | Out-Null
Write-Host "Source: $repo"
Write-Host "Browser: $browserCommit  engine: $engineCommit  dirty: $dirty"
Write-Host "Snapshot: $snapshot"

& dotnet build $project -c Debug -o $debug --nologo
if ($LASTEXITCODE -ne 0) { throw 'Debug build failed; the recorded current build was not changed.' }
if ((Get-Revision $repo) -ne $browserCommit -or (Get-Revision $engine) -ne $engineCommit -or
    (Get-Status $repo) -ne $browserStatus -or (Get-Status $engine) -ne $engineStatus) {
    throw 'Source revisions or status changed while building; the recorded current build was not changed.'
}
if (-not (Test-Path -LiteralPath (Join-Path $debug 'Nct.Browser.App.exe'))) { throw 'Missing Debug executable.' }
$info = Get-BuildInfo $debug
if ($info.Groups[1].Value -ne $browserCommit -or $info.Groups[2].Value -ne $engineCommit -or
    $info.Groups[3].Value -ne 'Debug' -or $info.Groups[5].Value -ne $dirty) {
    throw 'Debug embedded build provenance does not match; the recorded current build was not changed.'
}
Write-Host "Debug verified: $($info.Value)"

# LOCALE TRIM (cleanup T5, brief 2026-12-18): framework locale folders
# add eyeball weight (~4 MB, ~110 folders) to every snapshot while
# NCT's UI is English-only. Runs BEFORE the JSC guard so the guard
# verifies the final recorded bytes. Only culture-named directories
# whose entire contents are .mui files or a single *.resources.dll
# satellite go; en + en-US stay; anything else matching the name
# pattern is left alone and reported.
function Invoke-LocaleTrim([string]$debugDir) {
    $removed = 0
    [long]$bytes = 0
    foreach ($d in (Get-ChildItem -LiteralPath $debugDir -Directory)) {
        if ($d.Name -eq 'en' -or $d.Name -eq 'en-US') { continue }
        if ($d.Name -notmatch '^[a-z]{2,3}(-[A-Za-z0-9]+){0,2}$') { continue }
        $files = @(Get-ChildItem -LiteralPath $d.FullName -File)
        $subdirs = @(Get-ChildItem -LiteralPath $d.FullName -Directory)
        $allMui = ($files.Count -gt 0) -and ($subdirs.Count -eq 0) -and `
            ((@($files | Where-Object { $_.Extension -ne '.mui' })).Count -eq 0)
        $singleSat = ($files.Count -eq 1) -and ($subdirs.Count -eq 0) -and `
            ($files[0].Name -match '\.resources\.dll$')
        if ($allMui -or $singleSat) {
            $sz = ($files | Measure-Object Length -Sum).Sum
            Remove-Item -LiteralPath $d.FullName -Recurse -Force
            $removed++
            $bytes += $sz
        } else {
            Write-Host ("Locale trim left alone (unexpected contents): {0}" -f $d.FullName)
        }
    }
    Write-Host ("Locale trim removed {0} folders ({1} bytes)." -f $removed, $bytes)
}

Invoke-LocaleTrim $debug

$jscSize = Test-JscRealmExport (Join-Path $debug 'JavaScriptCore.dll')
Write-Host "JavaScriptCore guard passed: '$JscRealmExport' present ($jscSize bytes)."

# Record the verified snapshot as the current Debug build. The desktop
# icon is not touched: it runs tools\launch-debug.ps1, which reads this
# pointer. Restore the old pointer if writing or reading back fails.
$pointerPath = Join-Path $buildRoot 'current-debug.txt'
$exe = Join-Path $debug 'Nct.Browser.App.exe'
$oldPointer = if (Test-Path -LiteralPath $pointerPath) { Get-Content -LiteralPath $pointerPath -Raw } else { $null }
try {
    Set-Content -LiteralPath $pointerPath -Value @($exe, $info.Value) -Encoding ASCII
    $readBack = @(Get-Content -LiteralPath $pointerPath)
    if ($readBack.Count -lt 1 -or $readBack[0].Trim() -ne $exe) {
        throw "Pointer read-back failed: $pointerPath"
    }
} catch {
    if ($null -ne $oldPointer) { Set-Content -LiteralPath $pointerPath -Value $oldPointer -Encoding ASCII }
    throw
}
Write-Host "The current Debug build is now the verified snapshot: $snapshot"
Write-Host 'Already-open browser windows keep running their existing version; the desktop Debug icon (tools\launch-debug.ps1) launches the recorded build.'

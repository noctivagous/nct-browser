<#
.SYNOPSIS
All-in-one: rebuild the Debug snapshot if the desktop shortcut is not
current, then launch it.

.DESCRIPTION
Run from anywhere; the repo is the checkout this script lives in.

1. If the browser tree is clean, fetch and fast-forward pull the repo
   (and its layout-engine submodule) first, so "current" is judged
   against origin/main. A dirty tree is never pulled or discarded:
   the pull is skipped, the build below carries dirty=true, and the
   script says so. Pass -NoPull to skip the pull step entirely.
2. The Debug shortcut is current when its target's embedded NCTBUILD
   names this checkout's browser HEAD and engine HEAD, config=Debug,
   dirty=false, and both trees are clean. (dirty=true can never prove
   currency: it flags uncommitted content without identifying it.)
3. If not current, tools\refresh-shortcuts.ps1 builds and verifies a
   new snapshot and repoints the shortcut.
4. Any running browser from a different binary is stopped, the
   shortcut is launched, and the running process's path is verified
   against the shortcut target. If the current build is already
   running, it is left alone.

Release is never touched by this script.
#>
param([switch]$NoPull)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$engine = Join-Path $repo 'external\nct-layout-engine'
$desktop = [Environment]::GetFolderPath('Desktop')
$shortcutPath = Join-Path $desktop 'NCT Browser (Debug).lnk'
$shell = New-Object -ComObject WScript.Shell

function Get-Revision([string]$path) {
    $value = git -C $path rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read git revision in $path" }
    return $value.Trim()
}
function Test-Dirty([string]$path) {
    $lines = @(git -C $path status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw "Cannot read git status in $path" }
    return $lines.Count -gt 0
}
function Get-ShortcutTarget {
    if (-not (Test-Path -LiteralPath $shortcutPath)) { return $null }
    return $shell.CreateShortcut($shortcutPath).TargetPath
}
function Get-Embedded([string]$exePath) {
    if (-not $exePath -or -not (Test-Path -LiteralPath $exePath)) { return $null }
    $dll = Join-Path (Split-Path $exePath) 'Nct.Browser.App.dll'
    if (-not (Test-Path -LiteralPath $dll)) { return $null }
    $bytes = [IO.File]::ReadAllBytes($dll)
    foreach ($off in 0, 1) {
        $len = $bytes.Length - $off; if ($len % 2) { $len-- }
        $text = [Text.Encoding]::Unicode.GetString($bytes, $off, $len)
        $m = [regex]::Match($text, 'NCTBUILD\|browser=([0-9a-f]{40}|unknown)\|engine=([0-9a-f]{40}|unknown)\|config=(\w+)\|built=([^|]+)\|dirty=(true|false)')
        if ($m.Success) {
            return [PSCustomObject]@{ Browser = $m.Groups[1].Value; Engine = $m.Groups[2].Value; Config = $m.Groups[3].Value; Built = $m.Groups[4].Value; Dirty = $m.Groups[5].Value }
        }
    }
    return $null
}

# 1. Pull (clean trees only)
if (-not $NoPull) {
    if ((Test-Dirty $repo) -or (Test-Dirty $engine)) {
        Write-Host 'Working tree is dirty: skipping the pull. The build will be marked dirty=true and cannot be proven identical to any commit.'
    } else {
        git -C $repo fetch origin | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'git fetch failed' }
        git -C $repo merge --ff-only origin/main | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Fast-forward pull failed (local HEAD has diverged from origin/main); nothing was changed.' }
        git -C $repo submodule update --init external/nct-layout-engine | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Submodule update failed' }
        Write-Host "Pulled: browser $(Get-Revision $repo), engine $(Get-Revision $engine)"
    }
}

$head = Get-Revision $repo
$engineHead = Get-Revision $engine
$dirty = (Test-Dirty $repo) -or (Test-Dirty $engine)

# 2/3. Rebuild if the shortcut is not current
$target = Get-ShortcutTarget
$info = Get-Embedded $target
$current = $info -and -not $dirty -and $info.Browser -eq $head -and $info.Engine -eq $engineHead -and $info.Config -eq 'Debug' -and $info.Dirty -eq 'false'
if ($current) {
    Write-Host "Shortcut already current: browser=$head engine=$engineHead config=Debug dirty=false"
} else {
    if ($info) { Write-Host "Shortcut not current (target build: browser=$($info.Browser) engine=$($info.Engine) dirty=$($info.Dirty); checkout: browser=$head engine=$engineHead dirty=$dirty). Rebuilding..." }
    else { Write-Host 'Shortcut target has no readable build provenance. Rebuilding...' }
    & (Join-Path $PSScriptRoot 'refresh-shortcuts.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'refresh-shortcuts.ps1 failed; the shortcut was not changed and nothing was launched.' }
    $target = Get-ShortcutTarget
    $info = Get-Embedded $target
    if (-not $info -or $info.Browser -ne $head -or $info.Engine -ne $engineHead) {
        throw 'The rebuilt snapshot does not name the checkout revisions; not launching.'
    }
    Write-Host "Rebuilt: browser=$($info.Browser) engine=$($info.Engine) config=$($info.Config) dirty=$($info.Dirty)"
}

# 4. Launch (leaving an already-running current build alone)
$running = @(Get-Process Nct.Browser.App -ErrorAction SilentlyContinue)
$runningCurrent = @($running | Where-Object { $_.Path -eq $target })
if ($runningCurrent.Count -gt 0) {
    Write-Host "Already running the current build (pid $($runningCurrent[0].Id)): $target"
    return
}
if ($running.Count -gt 0) {
    Write-Host 'Stopping the running browser (it is an older/different binary)...'
    $running | Stop-Process -Force
    Start-Sleep -Seconds 2
}
Start-Process -FilePath $shortcutPath
Start-Sleep -Seconds 8
$now = @(Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target })
if ($now.Count -eq 0) { throw "The browser did not start from the shortcut target: $target" }
Write-Host "Launched (pid $($now[0].Id)): $target"
Write-Host "NCTBUILD|browser=$($info.Browser)|engine=$($info.Engine)|config=$($info.Config)|built=$($info.Built)|dirty=$($info.Dirty)"

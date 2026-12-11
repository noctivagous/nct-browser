<#
.SYNOPSIS
All-in-one: rebuild the Debug snapshot if it is not current, then launch it.
This is what the desktop "NCT Browser (Debug)" icon runs.

.DESCRIPTION
The desktop icon does NOT point at a built executable. It points at
this script (via powershell.exe), so double-clicking it always gives
the same guarantee: the current Debug build, built first if needed.

Which snapshot is current is recorded by tools\refresh-shortcuts.ps1
in C:\dev\nct-browser-snapshots\current-debug.txt (line 1: the exe
path; line 2: its NCTBUILD line). The desktop icon is never repointed
at a build.

Steps:
1. Self-heal the desktop icon: if "NCT Browser (Debug).lnk" does not
   point at this script in this checkout, repoint it (icon taken from
   the current snapshot's exe when one exists).
2. If the checkout is clean main, fetch and fast-forward pull the repo
   (and its layout-engine submodule), so "current" is judged against
   origin/main. Pass -NoPull to skip the pull step entirely.
2b. GUARD (2026-12-11): snapshots are built only from clean main. If
   this checkout is dirty or not on main, no build happens: the
   recorded build is launched unchanged and the script says so loudly.
   (An investigation once colonised this checkout and its builds
   silently became "the current Debug build".) Pass -AllowDirty to
   restore the old build-from-any-state behaviour; such a build is
   stamped dirty=true and can never prove currency (step 3).
3. The recorded snapshot is current when its embedded NCTBUILD names
   this checkout's browser HEAD and engine HEAD, config=Debug,
   dirty=false, and both trees are clean. (dirty=true can never prove
   currency: it flags uncommitted content without identifying it.)
4. If not current, tools\refresh-shortcuts.ps1 builds and verifies a
   new snapshot and updates the pointer.
5. Any running browser from a different binary is stopped, the
   recorded exe is launched directly, and the running process's path
   is verified. If the current build is already running, it is left
   alone.

Failures are appended to C:\dev\nct-browser-snapshots\launch-debug.log
and, when the script was started interactively (e.g. by double-click),
also shown in a message box. Release is never touched.
#>
param([switch]$NoPull, [switch]$AllowDirty)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$engine = Join-Path $repo 'external\nct-layout-engine'
$buildRoot = 'C:\dev\nct-browser-snapshots'
$pointerPath = Join-Path $buildRoot 'current-debug.txt'
$logPath = Join-Path $buildRoot 'launch-debug.log'
$desktop = [Environment]::GetFolderPath('Desktop')
$shortcutPath = Join-Path $desktop 'NCT Browser (Debug).lnk'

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
function Get-RecordedTarget {
    if (-not (Test-Path -LiteralPath $pointerPath)) { return $null }
    $lines = @(Get-Content -LiteralPath $pointerPath)
    if ($lines.Count -eq 0) { return $null }
    return $lines[0].Trim()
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
function Set-LauncherShortcut {
    $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $wantArgs = "-ExecutionPolicy Bypass -File `"$PSScriptRoot\launch-debug.ps1`""
    $shell = New-Object -ComObject WScript.Shell
    $recorded = Get-RecordedTarget
    $wantIcon = if ($recorded -and (Test-Path -LiteralPath $recorded)) { "$recorded,0" } else { $null }
    $needsSave = $true
    if (Test-Path -LiteralPath $shortcutPath) {
        $existing = $shell.CreateShortcut($shortcutPath)
        if ($existing.TargetPath -eq $psExe -and $existing.Arguments -eq $wantArgs -and $existing.WorkingDirectory -eq $repo -and
            (-not $wantIcon -or $existing.IconLocation -eq $wantIcon)) { $needsSave = $false }
    }
    if (-not $needsSave) { return }
    $link = $shell.CreateShortcut($shortcutPath)
    $link.TargetPath = $psExe
    $link.Arguments = $wantArgs
    $link.WorkingDirectory = $repo
    $link.Description = 'Builds the current Debug NCT Browser first if stale, then launches it (tools\launch-debug.ps1)'
    if ($wantIcon) { $link.IconLocation = $wantIcon }
    $link.Save()
    Write-Host "Desktop icon set to run this script: $shortcutPath"
}

try {
    New-Item -ItemType Directory -Path $buildRoot -Force | Out-Null
    Set-LauncherShortcut

    $branch = git -C $repo symbolic-ref --short -q HEAD
    if ($LASTEXITCODE -ne 0) { $branch = '' }

    # Pull (clean main only)
    if (-not $NoPull) {
        if ($branch -ne 'main' -or (Test-Dirty $repo) -or (Test-Dirty $engine)) {
            Write-Host "Checkout is not clean main (branch='$branch'): skipping the pull. Nothing will be pulled or discarded."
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

    # Rebuild if the recorded snapshot is not current
    $target = Get-RecordedTarget
    $info = Get-Embedded $target
    $current = $info -and -not $dirty -and $info.Browser -eq $head -and $info.Engine -eq $engineHead -and $info.Config -eq 'Debug' -and $info.Dirty -eq 'false'
    # Guard (2026-12-11): never build a snapshot from a checkout that is
    # not clean main. Launch the recorded build unchanged instead.
    $guardTripped = $false
    if (-not $AllowDirty -and ($branch -ne 'main' -or $dirty)) {
        $guardTripped = $true
        Write-Host "WARNING: this checkout is not clean main (branch='$branch', dirty=$dirty). No snapshot will be built from it."
        if (-not $target -or -not $info) { throw 'Checkout is not clean main and no recorded Debug build exists to launch.' }
        Write-Host "Launching the recorded Debug build unchanged: $target"
        Write-Host "NCTBUILD|browser=$($info.Browser)|engine=$($info.Engine)|config=$($info.Config)|built=$($info.Built)|dirty=$($info.Dirty)"
        $current = $true
    }
    if ($current) {
        if (-not $guardTripped) { Write-Host "Recorded Debug build already current: browser=$head engine=$engineHead config=Debug dirty=false" }
    } else {
        if ($info) { Write-Host "Recorded Debug build not current (build: browser=$($info.Browser) engine=$($info.Engine) dirty=$($info.Dirty); checkout: browser=$head engine=$engineHead dirty=$dirty). Rebuilding..." }
        else { Write-Host 'No recorded Debug build with readable provenance. Rebuilding...' }
        & (Join-Path $PSScriptRoot 'refresh-shortcuts.ps1')
        if ($LASTEXITCODE -ne 0) { throw 'refresh-shortcuts.ps1 failed; the recorded build was not changed and nothing was launched.' }
        $target = Get-RecordedTarget
        $info = Get-Embedded $target
        if (-not $info -or $info.Browser -ne $head -or $info.Engine -ne $engineHead) {
            throw 'The rebuilt snapshot does not name the checkout revisions; not launching.'
        }
        Write-Host "Rebuilt: browser=$($info.Browser) engine=$($info.Engine) config=$($info.Config) dirty=$($info.Dirty)"
        Set-LauncherShortcut
    }

    # Launch (leaving an already-running current build alone)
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
    Start-Process -FilePath $target -WorkingDirectory (Split-Path $target)
    Start-Sleep -Seconds 8
    $now = @(Get-Process Nct.Browser.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target })
    if ($now.Count -eq 0) { throw "The browser did not start from the recorded target: $target" }
    Write-Host "Launched (pid $($now[0].Id)): $target"
    Write-Host "NCTBUILD|browser=$($info.Browser)|engine=$($info.Engine)|config=$($info.Config)|built=$($info.Built)|dirty=$($info.Dirty)"
} catch {
    $stamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    Add-Content -LiteralPath $logPath -Value "$stamp  FAILED: $($_.Exception.Message)"
    Write-Host "launch-debug failed: $($_.Exception.Message)"
    Write-Host "Log: $logPath"
    if (-not [Console]::IsOutputRedirected) {
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.MessageBox]::Show("NCT Browser (Debug) could not build/launch:`n`n$($_.Exception.Message)`n`nLog: $logPath", 'NCT Browser launch failed') | Out-Null
    }
    exit 1
}
